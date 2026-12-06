// PrismaExplorerTap.dll
// -----------------------------------------------------------------------------
// TAP (Tool Attach Point) de XAML Diagnostics que Prisma carga dentro de explorer.exe
// con InitializeXamlDiagnosticsEx. En Windows 11 la barra de tareas es XAML y pinta su
// propio fondo ("BackgroundFill") encima del efecto de SetWindowCompositionAttribute.
// Este TAP observa el árbol visual y oculta ese fondo, la línea superior y el botón
// "mostrar escritorio" según los flags que manda Prisma.exe.
//
// Si una actualización de Windows cambia los nombres/tipos de estos elementos, el TAP
// lo detecta (status con fill=0, etc.) y Prisma genera un reporte con el árbol XAML.
// -----------------------------------------------------------------------------

#include <windows.h>
#include <unknwn.h>
#include <ocidl.h>
#include <xamlOM.h>

#include <winrt/base.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.System.h>
#include <winrt/Windows.UI.Xaml.h>
#include <winrt/Windows.UI.Xaml.Media.h>

#include <atomic>
#include <cwchar>
#include <deque>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <unordered_map>
#include <vector>

#include "Protocol.h"

namespace wux = winrt::Windows::UI::Xaml;
using winrt::Windows::System::DispatcherQueue;

namespace
{
    // {EEDF8256-52E6-4739-825D-00DCA7BF7EAE} — mantener igual que TapProtocol.cs
    constexpr CLSID CLSID_PrismaTap{ 0xeedf8256, 0x52e6, 0x4739, { 0x82, 0x5d, 0x00, 0xdc, 0xa7, 0xbf, 0x7e, 0xae } };

    constexpr UINT WM_DRAIN_OUTBOX = WM_APP + 20;
    constexpr UINT WM_HOST_EXITED = WM_APP + 21;
    constexpr UINT WM_SCHEDULE_STATUS = WM_APP + 22;
    constexpr UINT_PTR TIMER_STATUS = 1;

    constexpr wchar_t FrameType[] = L"Taskbar.TaskbarFrame";

    enum class Role { Fill, Stroke, Peek };

    struct Tracked
    {
        InstanceHandle handle{};
        Role role{};
        winrt::weak_ref<wux::UIElement> element;
        DispatcherQueue queue{ nullptr };
        double originalOpacity{ 1.0 };
        wux::Visibility originalVisibility{ wux::Visibility::Visible };
    };

    struct NodeInfo
    {
        InstanceHandle parent{};
        std::wstring type;
        std::wstring name;
    };

    struct FrameInfo
    {
        InstanceHandle handle{};
        winrt::weak_ref<wux::UIElement> element;
        DispatcherQueue queue{ nullptr };
    };

    HMODULE g_module{};
    winrt::com_ptr<IXamlDiagnostics> g_diag;
    winrt::com_ptr<IObjectWithSite> g_self;   // mantiene vivo el TAP
    std::atomic<bool> g_advised{ false };
    std::atomic<bool> g_threadStarted{ false };

    std::mutex g_mutex;
    std::unordered_map<InstanceHandle, NodeInfo> g_nodes;
    std::vector<std::shared_ptr<Tracked>> g_tracked;
    std::vector<FrameInfo> g_frames;

    std::atomic<uint32_t> g_flags{ 0 };
    std::atomic<HWND> g_tapWindow{ nullptr };
    std::atomic<DWORD> g_pendingPid{ 0 };

    // Solo se tocan desde el hilo de la ventana del TAP.
    DWORD g_hostPid = 0;
    HANDLE g_hostProcess = nullptr;
    HANDLE g_hostWait = nullptr;

    std::mutex g_outboxMutex;
    std::deque<std::pair<ULONG_PTR, std::wstring>> g_outbox;

    // ---------------------------------------------------------------- comunicación

    void Send(ULONG_PTR kind, std::wstring text)
    {
        {
            std::lock_guard lock(g_outboxMutex);
            if (g_outbox.size() > 256) g_outbox.pop_front();
            g_outbox.emplace_back(kind, std::move(text));
        }
        if (HWND w = g_tapWindow.load()) PostMessageW(w, WM_DRAIN_OUTBOX, 0, 0);
    }

    void SendError(const wchar_t* code, const std::wstring& message)
    {
        Send(PRISMA_CD_ERROR, std::wstring(code) + L"|" + message);
    }

    std::wstring HResultMessage(const winrt::hresult_error& e)
    {
        wchar_t buf[32];
        swprintf_s(buf, L"0x%08X ", static_cast<uint32_t>(e.code()));
        return buf + std::wstring(e.message());
    }

    void DrainOutbox()
    {
        std::deque<std::pair<ULONG_PTR, std::wstring>> items;
        {
            std::lock_guard lock(g_outboxMutex);
            items.swap(g_outbox);
        }

        HWND host = FindWindowW(nullptr, PRISMA_HOST_WINDOW_TITLE);
        if (!host) return;
        if (g_hostPid != 0)
        {
            DWORD pid = 0;
            GetWindowThreadProcessId(host, &pid);
            if (pid != g_hostPid) return;
        }

        for (auto& [kind, text] : items)
        {
            COPYDATASTRUCT cds{};
            cds.dwData = kind;
            cds.cbData = static_cast<DWORD>((text.size() + 1) * sizeof(wchar_t));
            cds.lpData = const_cast<wchar_t*>(text.c_str());
            SendMessageTimeoutW(host, WM_COPYDATA, reinterpret_cast<WPARAM>(g_tapWindow.load()),
                reinterpret_cast<LPARAM>(&cds), SMTO_ABORTIFHUNG | SMTO_BLOCK, 2000, nullptr);
        }
    }

    void MarkStatusDirty()
    {
        if (HWND w = g_tapWindow.load()) PostMessageW(w, WM_SCHEDULE_STATUS, 0, 0);
    }

    std::wstring BuildStatus()
    {
        int frames = 0, fill = 0, stroke = 0, peek = 0;
        {
            std::lock_guard lock(g_mutex);
            for (auto& f : g_frames) if (f.element.get()) ++frames;
            for (auto& t : g_tracked)
            {
                if (!t->element.get()) continue;
                switch (t->role)
                {
                case Role::Fill: ++fill; break;
                case Role::Stroke: ++stroke; break;
                case Role::Peek: ++peek; break;
                }
            }
        }
        wchar_t buf[160];
        swprintf_s(buf, L"frames=%d;fill=%d;stroke=%d;peek=%d;flags=%u", frames, fill, stroke, peek, g_flags.load());
        return buf;
    }

    // ---------------------------------------------------------------- aplicar estado

    bool IsHidden(Role role, uint32_t flags)
    {
        switch (role)
        {
        case Role::Fill: return (flags & PRISMA_FLAG_HIDE_FILL) != 0;
        case Role::Stroke: return (flags & PRISMA_FLAG_HIDE_STROKE) != 0;
        case Role::Peek: return (flags & PRISMA_FLAG_HIDE_PEEK) != 0;
        }
        return false;
    }

    // Debe correr en el hilo XAML del elemento.
    void ApplyOne(const std::shared_ptr<Tracked>& t)
    {
        auto el = t->element.get();
        if (!el) return;
        const bool hide = IsHidden(t->role, g_flags.load());

        if (t->role == Role::Peek)
        {
            const auto v = hide ? wux::Visibility::Collapsed : t->originalVisibility;
            if (el.Visibility() != v) el.Visibility(v);
        }
        else
        {
            const double o = hide ? 0.0 : t->originalOpacity;
            if (el.Opacity() != o) el.Opacity(o);
        }
    }

    void ApplyAll()
    {
        std::vector<std::shared_ptr<Tracked>> copy;
        {
            std::lock_guard lock(g_mutex);
            copy = g_tracked;
        }
        for (auto& t : copy)
        {
            if (!t->queue) continue;
            t->queue.TryEnqueue([t]
            {
                try { ApplyOne(t); }
                catch (const winrt::hresult_error& e) { SendError(L"apply", HResultMessage(e)); }
                catch (...) {}
            });
        }
        MarkStatusDirty();
    }

    // ---------------------------------------------------------------- árbol visual

    bool HasAncestorTypeLocked(InstanceHandle handle, const wchar_t* type)
    {
        auto it = g_nodes.find(handle);
        for (int depth = 0; it != g_nodes.end() && depth < 256; ++depth)
        {
            auto parent = it->second.parent;
            if (parent == 0) return false;
            it = g_nodes.find(parent);
            if (it != g_nodes.end() && it->second.type == type) return true;
        }
        return false;
    }

    wux::UIElement ElementFromHandle(InstanceHandle handle)
    {
        winrt::Windows::Foundation::IInspectable obj;
        winrt::check_hresult(g_diag->GetIInspectableFromHandle(
            handle, reinterpret_cast<::IInspectable**>(winrt::put_abi(obj))));
        return obj.try_as<wux::UIElement>();
    }

    void Track(InstanceHandle handle, Role role)
    {
        auto el = ElementFromHandle(handle);
        if (!el) return;

        auto t = std::make_shared<Tracked>();
        t->handle = handle;
        t->role = role;
        t->element = winrt::make_weak(el);
        t->queue = DispatcherQueue::GetForCurrentThread();
        t->originalOpacity = el.Opacity();
        t->originalVisibility = el.Visibility();

        // Si explorer (o un VisualState) vuelve a cambiar la propiedad, la re-forzamos.
        const auto dp = role == Role::Peek ? wux::UIElement::VisibilityProperty() : wux::UIElement::OpacityProperty();
        std::weak_ptr<Tracked> weak = t;
        el.RegisterPropertyChangedCallback(dp, [weak](wux::DependencyObject const&, wux::DependencyProperty const&)
        {
            if (auto s = weak.lock())
            {
                try { ApplyOne(s); } catch (...) {}
            }
        });

        {
            std::lock_guard lock(g_mutex);
            g_tracked.push_back(t);
        }
        ApplyOne(t);
        MarkStatusDirty();
    }

    void TrackFrame(InstanceHandle handle)
    {
        auto el = ElementFromHandle(handle);
        if (!el) return;
        {
            std::lock_guard lock(g_mutex);
            g_frames.push_back({ handle, winrt::make_weak(el), DispatcherQueue::GetForCurrentThread() });
        }
        MarkStatusDirty();
    }

    bool IsPeekCandidate(const std::wstring& type, const std::wstring& name)
    {
        return name == L"ShowDesktopStack" || type.find(L"ShowDesktopButton") != std::wstring::npos;
    }

    void DumpTree(winrt::Windows::Foundation::IInspectable const& node, int depth, std::wstring& out, int& count)
    {
        if (count++ > 1500 || depth > 18 || out.size() > 180000) return;

        out.append(static_cast<size_t>(depth) * 2, L' ');
        out += winrt::get_class_name(node);
        if (auto fe = node.try_as<wux::FrameworkElement>())
        {
            if (!fe.Name().empty()) { out += L" #"; out += fe.Name(); }
            wchar_t buf[96];
            swprintf_s(buf, L"  [op=%.2f vis=%d]", fe.Opacity(), static_cast<int>(fe.Visibility()));
            out += buf;
        }
        out += L"\n";

        auto dobj = node.try_as<wux::DependencyObject>();
        if (!dobj) return;
        const int n = wux::Media::VisualTreeHelper::GetChildrenCount(dobj);
        for (int i = 0; i < n; ++i)
            DumpTree(wux::Media::VisualTreeHelper::GetChild(dobj, i), depth + 1, out, count);
    }

    void RequestDump()
    {
        FrameInfo frame;
        {
            std::lock_guard lock(g_mutex);
            for (auto& f : g_frames) if (f.element.get()) { frame = f; break; }
        }
        if (!frame.queue)
        {
            Send(PRISMA_CD_DUMP, L"(no hay ningún Taskbar.TaskbarFrame vivo para volcar)");
            return;
        }
        frame.queue.TryEnqueue([frame]
        {
            try
            {
                auto el = frame.element.get();
                if (!el) return;
                winrt::Windows::Foundation::IInspectable root = el;
                if (auto xr = el.XamlRoot())
                    if (auto content = xr.Content()) root = content;

                std::wstring out;
                int count = 0;
                DumpTree(root, 0, out, count);
                Send(PRISMA_CD_DUMP, out);
            }
            catch (const winrt::hresult_error& e) { SendError(L"dump", HResultMessage(e)); }
        });
    }

    // ---------------------------------------------------------------- host (Prisma.exe)

    void CALLBACK OnHostExited(PVOID, BOOLEAN)
    {
        if (HWND w = g_tapWindow.load()) PostMessageW(w, WM_HOST_EXITED, 0, 0);
    }

    void DetachHost()
    {
        if (g_hostWait) { UnregisterWait(g_hostWait); g_hostWait = nullptr; }
        if (g_hostProcess) { CloseHandle(g_hostProcess); g_hostProcess = nullptr; }
        g_hostPid = 0;
    }

    void AttachHost(DWORD pid)
    {
        DetachHost();
        g_hostProcess = OpenProcess(SYNCHRONIZE, FALSE, pid);
        if (!g_hostProcess)
        {
            SendError(L"attach", L"OpenProcess falló: " + std::to_wstring(GetLastError()));
            return;
        }
        g_hostPid = pid;
        RegisterWaitForSingleObject(&g_hostWait, g_hostProcess, OnHostExited, nullptr, INFINITE, WT_EXECUTEONLYONCE);
        Send(PRISMA_CD_HELLO, std::wstring(L"version=") + PRISMA_TAP_VERSION + L";pid=" + std::to_wstring(GetCurrentProcessId()));
        Send(PRISMA_CD_STATUS, BuildStatus());
    }

    LRESULT CALLBACK TapWndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
        case PRISMA_WM_SET_FLAGS:
            g_flags = static_cast<uint32_t>(wParam);
            ApplyAll();
            return 0;
        case PRISMA_WM_REQUEST_DUMP:
            RequestDump();
            return 0;
        case PRISMA_WM_ATTACH:
            AttachHost(static_cast<DWORD>(wParam));
            return 0;
        case PRISMA_WM_REQUEST_STATUS:
            Send(PRISMA_CD_STATUS, BuildStatus());
            return 0;
        case WM_HOST_EXITED:
            // Prisma se cerró (o crasheó): restaurar la barra original.
            g_flags = 0;
            ApplyAll();
            DetachHost();
            return 0;
        case WM_SCHEDULE_STATUS:
            SetTimer(hwnd, TIMER_STATUS, 500, nullptr);
            return 0;
        case WM_TIMER:
            if (wParam == TIMER_STATUS)
            {
                KillTimer(hwnd, TIMER_STATUS);
                Send(PRISMA_CD_STATUS, BuildStatus());
            }
            return 0;
        case WM_DRAIN_OUTBOX:
            DrainOutbox();
            return 0;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    DWORD WINAPI TapThread(LPVOID)
    {
        WNDCLASSEXW wc{ sizeof(wc) };
        wc.lpfnWndProc = TapWndProc;
        wc.hInstance = g_module;
        wc.lpszClassName = PRISMA_TAP_WINDOW_CLASS;
        RegisterClassExW(&wc);

        HWND hwnd = CreateWindowExW(0, PRISMA_TAP_WINDOW_CLASS, L"", 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, g_module, nullptr);
        if (!hwnd) return 1;
        g_tapWindow = hwnd;

        if (DWORD pid = g_pendingPid.exchange(0)) AttachHost(pid);

        MSG msg;
        while (GetMessageW(&msg, nullptr, 0, 0) > 0)
        {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        return 0;
    }

    // ---------------------------------------------------------------- TAP COM

    struct PrismaTap : winrt::implements<PrismaTap, IObjectWithSite, IVisualTreeServiceCallback2, winrt::non_agile>
    {
        // IObjectWithSite
        HRESULT STDMETHODCALLTYPE SetSite(IUnknown* site) noexcept override
        try
        {
            if (!site) return S_OK;

            // Fijar el módulo: explorer no debe descargarlo mientras haya hilos/callbacks vivos.
            HMODULE pinned{};
            GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
                reinterpret_cast<LPCWSTR>(&TapThread), &pinned);

            winrt::com_ptr<IXamlDiagnostics> diag;
            winrt::check_hresult(site->QueryInterface(IID_PPV_ARGS(diag.put())));

            DWORD pid = 0;
            BSTR init = nullptr;
            if (SUCCEEDED(diag->GetInitializationData(&init)) && init)
            {
                pid = static_cast<DWORD>(wcstoul(init, nullptr, 10));
                SysFreeString(init);
            }

            if (!g_threadStarted.exchange(true))
            {
                g_pendingPid = pid;
                if (HANDLE th = CreateThread(nullptr, 0, TapThread, nullptr, 0, nullptr)) CloseHandle(th);
            }
            else if (HWND w = g_tapWindow.load())
            {
                PostMessageW(w, PRISMA_WM_ATTACH, pid, 0);
            }

            if (g_advised.exchange(true)) return S_OK;   // ya estamos observando el árbol

            g_diag = diag;
            g_self.copy_from(static_cast<IObjectWithSite*>(this));

            // AdviseVisualTreeChange se bloquea si se llama desde el hilo XAML: usar otro hilo.
            auto vts = diag.as<IVisualTreeService3>();
            winrt::com_ptr<IVisualTreeServiceCallback2> callback;
            callback.copy_from(static_cast<IVisualTreeServiceCallback2*>(this));
            std::thread([vts, callback]
            {
                const HRESULT hr = vts->AdviseVisualTreeChange(callback.get());
                if (FAILED(hr))
                {
                    wchar_t buf[64];
                    swprintf_s(buf, L"AdviseVisualTreeChange 0x%08X", static_cast<uint32_t>(hr));
                    SendError(L"advise", buf);
                    g_advised = false;
                }
            }).detach();

            return S_OK;
        }
        catch (const winrt::hresult_error& e)
        {
            SendError(L"setsite", HResultMessage(e));
            return e.code();
        }
        catch (...) { return E_FAIL; }

        HRESULT STDMETHODCALLTYPE GetSite(REFIID riid, void** ppv) noexcept override
        {
            if (!g_diag) { *ppv = nullptr; return E_FAIL; }
            return g_diag->QueryInterface(riid, ppv);
        }

        // IVisualTreeServiceCallback
        HRESULT STDMETHODCALLTYPE OnVisualTreeChange(ParentChildRelation relation, VisualElement element, VisualMutationType mutation) noexcept override
        try
        {
            if (mutation == Add)
            {
                std::wstring type = element.Type ? element.Type : L"";
                std::wstring name = element.Name ? element.Name : L"";
                bool underFrame;
                {
                    std::lock_guard lock(g_mutex);
                    g_nodes[element.Handle] = { relation.Parent, type, name };
                    underFrame = HasAncestorTypeLocked(element.Handle, FrameType);
                }

                if (type == FrameType) TrackFrame(element.Handle);
                else if (underFrame && name == L"BackgroundFill") Track(element.Handle, Role::Fill);
                else if (underFrame && name == L"BackgroundStroke") Track(element.Handle, Role::Stroke);
                else if (IsPeekCandidate(type, name)) Track(element.Handle, Role::Peek);
            }
            else if (mutation == Remove)
            {
                std::lock_guard lock(g_mutex);
                g_nodes.erase(element.Handle);
                std::erase_if(g_tracked, [&](auto& t) { return t->handle == element.Handle; });
                std::erase_if(g_frames, [&](auto& f) { return f.handle == element.Handle; });
                MarkStatusDirty();
            }
            return S_OK;
        }
        catch (const winrt::hresult_error& e)
        {
            SendError(L"tree", HResultMessage(e));
            return S_OK;
        }
        catch (...) { return S_OK; }

        // IVisualTreeServiceCallback2
        HRESULT STDMETHODCALLTYPE OnElementStateChanged(InstanceHandle, VisualElementState, LPCWSTR) noexcept override
        {
            return S_OK;
        }
    };

    struct PrismaTapFactory : winrt::implements<PrismaTapFactory, IClassFactory, winrt::non_agile>
    {
        HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID riid, void** ppv) noexcept override
        try
        {
            *ppv = nullptr;
            if (outer) return CLASS_E_NOAGGREGATION;
            return winrt::make_self<PrismaTap>()->QueryInterface(riid, ppv);
        }
        catch (...) { return winrt::to_hresult(); }

        HRESULT STDMETHODCALLTYPE LockServer(BOOL) noexcept override { return S_OK; }
    };
}

// ---------------------------------------------------------------- exports

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = module;
        DisableThreadLibraryCalls(module);
    }
    return TRUE;
}

_Use_decl_annotations_ STDAPI DllGetClassObject(REFCLSID clsid, REFIID riid, LPVOID* ppv)
try
{
    *ppv = nullptr;
    if (clsid != CLSID_PrismaTap) return CLASS_E_CLASSNOTAVAILABLE;
    return winrt::make_self<PrismaTapFactory>()->QueryInterface(riid, ppv);
}
catch (...) { return winrt::to_hresult(); }

_Use_decl_annotations_ STDAPI DllCanUnloadNow()
{
    return S_FALSE;
}
