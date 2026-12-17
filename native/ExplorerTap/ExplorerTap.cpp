// PrismaExplorerTap.dll
// -----------------------------------------------------------------------------
// TAP (Tool Attach Point) de XAML Diagnostics que Prisma carga dentro de explorer.exe
// con InitializeXamlDiagnosticsEx. En Windows 11 la barra de tareas es XAML y pinta su
// propio fondo ("BackgroundFill") encima del efecto de SetWindowCompositionAttribute.
// Este TAP observa el árbol visual y oculta ese fondo, la línea superior y el botón
// "mostrar escritorio" según los flags que manda Prisma.exe.
// Desde v2 también puede reemplazar el pincel de ese fondo por un AcrylicBrush (desenfoque
// real con el tinte que elige el usuario), porque en Windows 11 el acento BlurBehind se ve negro.
// Desde v3 cada barra (un monitor cada una) tiene su propio estado, y el desenfoque es un
// pincel propio (GaussianBlur de Composition) con el radio de blur_radius.
//
// Si una actualización de Windows cambia los nombres/tipos de estos elementos, el TAP
// lo detecta (status con fill=0, etc.) y Prisma genera un reporte con el árbol XAML.
// -----------------------------------------------------------------------------

#include <windows.h>
#include <unknwn.h>
#include <ocidl.h>
#include <xamlOM.h>
#include <initguid.h>
#include <d2d1_1.h>
#include <d2d1effects.h>
#include <windows.graphics.effects.interop.h>
#include <windows.ui.xaml.hosting.desktopwindowxamlsource.h>

#include <winrt/base.h>
#undef GetCurrentTime // macro de windows.h que choca con Windows.UI.Xaml.Media.Animation
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Effects.h>
#include <winrt/Windows.System.h>
#include <winrt/Windows.UI.h>
#include <winrt/Windows.UI.Composition.h>
#include <winrt/Windows.UI.Xaml.h>
#include <winrt/Windows.UI.Xaml.Controls.h>
#include <winrt/Windows.UI.Xaml.Hosting.h>
#include <winrt/Windows.UI.Xaml.Media.h>
#include <winrt/Windows.UI.Xaml.Shapes.h>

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
namespace wuxm = winrt::Windows::UI::Xaml::Media;
namespace wuc = winrt::Windows::UI::Composition;
namespace wge = winrt::Windows::Graphics::Effects;
namespace wf = winrt::Windows::Foundation;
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

        // Barra (Shell_TrayWnd / Shell_SecondaryTrayWnd) a la que pertenece. Se resuelve en el hilo XAML.
        HWND taskbar{ nullptr };
        bool taskbarLogged{ false };

        // Solo Role::Fill: pincel de Windows y el que pusimos nosotros (si hay).
        wuxm::Brush originalBrush{ nullptr };
        wuxm::Brush appliedBrush{ nullptr };
        uint64_t appliedKey{ 0 };
    };

    // Estado pedido para una barra: lo que viene empaquetado en PRISMA_PACK_LOOK.
    struct Look
    {
        uint32_t argb{};
        uint32_t flags{};
        uint32_t mode{};
        uint32_t radius{};

        static Look Unpack(uint64_t v)
        {
            return { static_cast<uint32_t>(v), static_cast<uint32_t>((v >> 32) & 0xFF),
                     static_cast<uint32_t>((v >> 40) & 0xFF), static_cast<uint32_t>((v >> 48) & 0xFF) };
        }
        // Lo que define el pincel (sin los flags): si no cambia, se reutiliza el pincel aplicado.
        uint64_t BrushKey() const { return PRISMA_PACK_LOOK(argb, 0, mode, radius); }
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
    // Nodos DesktopWindowXamlSource: cada barra es una isla XAML, y su ventana sale de acá.
    std::unordered_map<InstanceHandle, winrt::com_ptr<IDesktopWindowXamlSourceNative>> g_sources;
    // Estado por barra (v3), indexado por la ventana de la barra.
    std::unordered_map<HWND, uint64_t> g_looks;

    // Estado por defecto (v1/v2): para barras sin estado propio.
    std::atomic<uint32_t> g_flags{ 0 };
    // (modo << 32) | color ARGB, para leerlos juntos sin lock.
    std::atomic<uint64_t> g_backdrop{ 0 };

    uint32_t BackdropMode(uint64_t b) { return static_cast<uint32_t>(b >> 32); }

    constexpr wchar_t XamlSourceType[] = L"Windows.UI.Xaml.Hosting.DesktopWindowXamlSource";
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
        int frames = 0, fill = 0, stroke = 0, peek = 0, bound = 0;
        {
            std::lock_guard lock(g_mutex);
            for (auto& f : g_frames) if (f.element.get()) ++frames;
            for (auto& t : g_tracked)
            {
                if (!t->element.get()) continue;
                if (t->taskbar) ++bound;
                switch (t->role)
                {
                case Role::Fill: ++fill; break;
                case Role::Stroke: ++stroke; break;
                case Role::Peek: ++peek; break;
                }
            }
        }
        wchar_t buf[192];
        swprintf_s(buf, L"frames=%d;fill=%d;stroke=%d;peek=%d;flags=%u;backdrop=%u;bound=%d",
            frames, fill, stroke, peek, g_flags.load(), BackdropMode(g_backdrop.load()), bound);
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

    // ---------------------------------------------------------------- estado por barra

    // Debe correr en el hilo XAML del elemento. Sube por el árbol hasta su isla XAML
    // (DesktopWindowXamlSource); la ventana raíz de la isla es la barra.
    void ResolveTaskbar(Tracked& t)
    {
        if (t.taskbar) return;
        winrt::com_ptr<IDesktopWindowXamlSourceNative> source;
        {
            std::lock_guard lock(g_mutex);
            auto it = g_nodes.find(t.handle);
            for (int depth = 0; it != g_nodes.end() && depth < 256; ++depth)
            {
                if (auto s = g_sources.find(it->first); s != g_sources.end()) { source = s->second; break; }
                if (it->second.parent == 0) break;
                it = g_nodes.find(it->second.parent);
            }
        }
        if (!source) return;
        HWND island = nullptr;
        if (FAILED(source->get_WindowHandle(&island)) || !island) return;
        t.taskbar = GetAncestor(island, GA_ROOT);
    }

    // Lo pedido para esa barra; si no hay nada propio, el estado por defecto (SET_FLAGS + SET_BACKDROP).
    Look LookFor(HWND taskbar)
    {
        if (taskbar)
        {
            std::lock_guard lock(g_mutex);
            if (auto it = g_looks.find(taskbar); it != g_looks.end()) return Look::Unpack(it->second);
        }
        const uint64_t b = g_backdrop.load();
        return { static_cast<uint32_t>(b), g_flags.load(), BackdropMode(b), PRISMA_RADIUS_LEGACY };
    }

    // ---------------------------------------------------------------- pincel del fondo

    // BackgroundFill es un Shape (Rectangle) en las builds conocidas; por las dudas se
    // soportan también Border/Panel/Control.
    wux::DependencyProperty BrushProperty(wux::UIElement const& el)
    {
        if (el.try_as<wux::Shapes::Shape>()) return wux::Shapes::Shape::FillProperty();
        if (el.try_as<wux::Controls::Border>()) return wux::Controls::Border::BackgroundProperty();
        if (el.try_as<wux::Controls::Panel>()) return wux::Controls::Panel::BackgroundProperty();
        if (el.try_as<wux::Controls::Control>()) return wux::Controls::Control::BackgroundProperty();
        return nullptr;
    }

    wuxm::Brush GetBrush(wux::UIElement const& el, wux::DependencyProperty const& dp)
    {
        return el.GetValue(dp).try_as<wuxm::Brush>();
    }

    std::wstring DescribeBrush(wuxm::Brush const& brush)
    {
        if (!brush) return L"(null)";
        std::wstring out(winrt::get_class_name(brush));
        if (auto a = brush.try_as<wuxm::AcrylicBrush>())
        {
            wchar_t buf[160];
            const auto c = a.TintColor();
            const auto lum = a.TintLuminosityOpacity();
            swprintf_s(buf, L" source=%d tint=#%02X%02X%02X%02X tintOpacity=%.2f lum=%.2f",
                static_cast<int>(a.BackgroundSource()), c.R, c.G, c.B, c.A, a.TintOpacity(), lum ? lum.Value() : -1.0);
            out += buf;
        }
        return out;
    }

    // Efecto de Direct2D descrito para Composition: lo mismo que hace Win2D, sin depender de él.
    struct D2DEffect : winrt::implements<D2DEffect, wge::IGraphicsEffect, wge::IGraphicsEffectSource,
        ABI::Windows::Graphics::Effects::IGraphicsEffectD2D1Interop>
    {
        D2DEffect(GUID id, std::vector<wf::IInspectable> props, std::vector<wge::IGraphicsEffectSource> sources)
            : m_id(id), m_props(std::move(props)), m_sources(std::move(sources)) {}

        winrt::hstring Name() const { return m_name; }
        void Name(winrt::hstring const& name) { m_name = name; }

        HRESULT STDMETHODCALLTYPE GetEffectId(GUID* id) noexcept override
        {
            *id = m_id;
            return S_OK;
        }

        HRESULT STDMETHODCALLTYPE GetNamedPropertyMapping(LPCWSTR, UINT*,
            ABI::Windows::Graphics::Effects::GRAPHICS_EFFECT_PROPERTY_MAPPING*) noexcept override
        {
            return E_INVALIDARG; // no hay propiedades animables
        }

        HRESULT STDMETHODCALLTYPE GetPropertyCount(UINT* count) noexcept override
        {
            *count = static_cast<UINT>(m_props.size());
            return S_OK;
        }

        HRESULT STDMETHODCALLTYPE GetProperty(UINT index, ABI::Windows::Foundation::IPropertyValue** value) noexcept override
        {
            *value = nullptr;
            if (index >= m_props.size()) return E_BOUNDS;
            return winrt::get_unknown(m_props[index])->QueryInterface(value);
        }

        HRESULT STDMETHODCALLTYPE GetSource(UINT index, ABI::Windows::Graphics::Effects::IGraphicsEffectSource** source) noexcept override
        {
            *source = nullptr;
            if (index >= m_sources.size()) return E_BOUNDS;
            return winrt::get_unknown(m_sources[index])->QueryInterface(source);
        }

        HRESULT STDMETHODCALLTYPE GetSourceCount(UINT* count) noexcept override
        {
            *count = static_cast<UINT>(m_sources.size());
            return S_OK;
        }

    private:
        GUID m_id;
        std::vector<wf::IInspectable> m_props;
        std::vector<wge::IGraphicsEffectSource> m_sources;
        winrt::hstring m_name;
    };

    // Pincel XAML que envuelve el de Composition armado en MakeBlurBrush.
    struct BlurBrush : wuxm::XamlCompositionBrushBaseT<BlurBrush>
    {
        explicit BlurBrush(wuc::CompositionBrush brush) : m_brush(std::move(brush)) {}

        void OnConnected()
        {
            if (!CompositionBrush()) CompositionBrush(m_brush);
        }

        void OnDisconnected()
        {
            CompositionBrush(nullptr);
        }

    private:
        wuc::CompositionBrush m_brush;
    };

    std::atomic<bool> g_blurFailed{ false };

    winrt::Windows::UI::Color FallbackColor(uint32_t argb)
    {
        // Sin efectos de transparencia (o en ahorro de batería) XAML usa este color sólido.
        const uint8_t a = static_cast<uint8_t>(argb >> 24);
        return { static_cast<uint8_t>(a > 204 ? 0xFF : 0xCC), static_cast<uint8_t>(argb >> 16),
                 static_cast<uint8_t>(argb >> 8), static_cast<uint8_t>(argb) };
    }

    // Desenfoque gaussiano de lo que hay detrás (BackdropBrush) con el radio pedido, y el tinte encima.
    // Se arma todo acá (y no en OnConnected) para que un error caiga en el try de quien llama.
    wuxm::Brush MakeBlurBrush(wux::UIElement const& el, uint32_t radius, uint32_t argb)
    {
        const auto compositor = wux::Hosting::ElementCompositionPreview::GetElementVisual(el).Compositor();

        wge::IGraphicsEffect effect = winrt::make<D2DEffect>(CLSID_D2D1GaussianBlur,
            std::vector<wf::IInspectable>{
                wf::PropertyValue::CreateSingle(static_cast<float>(radius)),
                wf::PropertyValue::CreateUInt32(D2D1_GAUSSIANBLUR_OPTIMIZATION_BALANCED),
                wf::PropertyValue::CreateUInt32(D2D1_BORDER_MODE_HARD), // sin bordes oscuros
            },
            std::vector<wge::IGraphicsEffectSource>{ wuc::CompositionEffectSourceParameter(L"backdrop") });

        if ((argb >> 24) != 0)
        {
            const float rgba[4]{ ((argb >> 16) & 0xFF) / 255.0f, ((argb >> 8) & 0xFF) / 255.0f,
                                 (argb & 0xFF) / 255.0f, (argb >> 24) / 255.0f };
            wge::IGraphicsEffectSource tint = winrt::make<D2DEffect>(CLSID_D2D1Flood,
                std::vector<wf::IInspectable>{ wf::PropertyValue::CreateSingleArray(rgba) },
                std::vector<wge::IGraphicsEffectSource>{});
            effect = winrt::make<D2DEffect>(CLSID_D2D1Composite,
                std::vector<wf::IInspectable>{ wf::PropertyValue::CreateUInt32(D2D1_COMPOSITE_MODE_SOURCE_OVER) },
                std::vector<wge::IGraphicsEffectSource>{ effect.as<wge::IGraphicsEffectSource>(), tint });
        }

        auto brush = compositor.CreateEffectFactory(effect).CreateBrush();
        brush.SetSourceParameter(L"backdrop", compositor.CreateBackdropBrush());

        wuxm::XamlCompositionBrushBase xaml = winrt::make<BlurBrush>(brush);
        xaml.FallbackColor(FallbackColor(argb));
        return xaml;
    }

    wuxm::Brush MakeAcrylicBrush(Look const& look, wuxm::Brush const& original)
    {
        const winrt::Windows::UI::Color tint{ 0xFF, static_cast<uint8_t>(look.argb >> 16),
            static_cast<uint8_t>(look.argb >> 8), static_cast<uint8_t>(look.argb) };

        wuxm::AcrylicBrush brush;
        // Misma fuente que el pincel de Windows (es la que desenfoca bien en esta build). Si no es
        // acrílico, Backdrop: HostBackdrop depende del host backdrop de DWM, que sale negro en 26300.
        const auto native = original ? original.try_as<wuxm::AcrylicBrush>() : nullptr;
        brush.BackgroundSource(native ? native.BackgroundSource() : wuxm::AcrylicBackgroundSource::Backdrop);
        brush.TintColor(tint);
        brush.TintOpacity(static_cast<double>(look.argb >> 24) / 255.0);
        if (look.mode == PRISMA_BACKDROP_BLUR)
            brush.TintLuminosityOpacity(winrt::box_value(0.0).as<wf::IReference<double>>());
        brush.FallbackColor(FallbackColor(look.argb));
        return brush;
    }

    wuxm::Brush MakeBackdropBrush(wux::UIElement const& el, Look const& look, wuxm::Brush const& original)
    {
        if (look.mode == PRISMA_BACKDROP_BLUR && look.radius != PRISMA_RADIUS_LEGACY && !g_blurFailed.load())
        {
            try { return MakeBlurBrush(el, look.radius, look.argb); }
            catch (const winrt::hresult_error& e)
            {
                // Si Composition no acepta el efecto, se queda con el acrílico sin luminosidad (como v2).
                if (!g_blurFailed.exchange(true)) SendError(L"blur", HResultMessage(e));
            }
        }
        return MakeAcrylicBrush(look, original);
    }

    // Debe correr en el hilo XAML del elemento.
    void ApplyBackdrop(const std::shared_ptr<Tracked>& t, wux::UIElement const& el, Look const& look)
    {
        const auto dp = BrushProperty(el);
        if (!dp) return;
        const auto current = GetBrush(el, dp);

        if (look.mode == PRISMA_BACKDROP_NONE)
        {
            if (t->appliedBrush && current == t->appliedBrush) el.SetValue(dp, t->originalBrush);
            t->appliedBrush = nullptr;
            t->appliedKey = 0;
            return;
        }

        // Windows cambió el pincel (tema, VisualState): ése pasa a ser el original a restaurar.
        if (!t->appliedBrush || current != t->appliedBrush) t->originalBrush = current;
        if (!t->appliedBrush || t->appliedKey != look.BrushKey())
        {
            t->appliedBrush = MakeBackdropBrush(el, look, t->originalBrush);
            t->appliedKey = look.BrushKey();
        }
        if (current != t->appliedBrush) el.SetValue(dp, t->appliedBrush);
    }

    // Debe correr en el hilo XAML del elemento.
    void ApplyOne(const std::shared_ptr<Tracked>& t)
    {
        auto el = t->element.get();
        if (!el) return;

        ResolveTaskbar(*t);
        if (t->taskbar && !t->taskbarLogged && t->role == Role::Fill)
        {
            t->taskbarLogged = true;
            wchar_t cls[64]{};
            GetClassNameW(t->taskbar, cls, 64);
            wchar_t buf[128];
            swprintf_s(buf, L"BackgroundFill de %s 0x%llX", cls, reinterpret_cast<unsigned long long>(t->taskbar));
            Send(PRISMA_CD_LOG, buf);
        }

        const Look look = LookFor(t->taskbar);
        bool hide = IsHidden(t->role, look.flags);

        if (t->role == Role::Fill)
        {
            ApplyBackdrop(t, el, look);
            if (look.mode != PRISMA_BACKDROP_NONE) hide = false; // el fondo ES el efecto
        }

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
        auto reapply = [weak](wux::DependencyObject const&, wux::DependencyProperty const&)
        {
            if (auto s = weak.lock())
            {
                try { ApplyOne(s); } catch (...) {}
            }
        };
        el.RegisterPropertyChangedCallback(dp, reapply);
        if (role == Role::Fill)
        {
            t->originalBrush = nullptr;
            if (const auto brushDp = BrushProperty(el))
            {
                t->originalBrush = GetBrush(el, brushDp);
                el.RegisterPropertyChangedCallback(brushDp, reapply);
                Send(PRISMA_CD_LOG, L"BackgroundFill: " + DescribeBrush(t->originalBrush));
            }
        }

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

    void TrackSource(InstanceHandle handle)
    {
        winrt::Windows::Foundation::IInspectable obj;
        winrt::check_hresult(g_diag->GetIInspectableFromHandle(
            handle, reinterpret_cast<::IInspectable**>(winrt::put_abi(obj))));
        if (auto native = obj.try_as<IDesktopWindowXamlSourceNative>())
        {
            std::lock_guard lock(g_mutex);
            g_sources[handle] = native;
        }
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
        case PRISMA_WM_SET_BACKDROP:
            g_backdrop = (static_cast<uint64_t>(static_cast<uint32_t>(wParam)) << 32) | static_cast<uint32_t>(lParam);
            ApplyAll();
            return 0;
        case PRISMA_WM_SET_TASKBAR:
        {
            const auto taskbar = reinterpret_cast<HWND>(wParam);
            {
                std::lock_guard lock(g_mutex);
                if (!taskbar) g_looks.clear();
                else g_looks[taskbar] = static_cast<uint64_t>(lParam);
            }
            ApplyAll();
            return 0;
        }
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
            g_backdrop = 0;
            {
                std::lock_guard lock(g_mutex);
                g_looks.clear();
            }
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

                if (type == XamlSourceType) TrackSource(element.Handle);
                else if (type == FrameType) TrackFrame(element.Handle);
                else if (underFrame && name == L"BackgroundFill") Track(element.Handle, Role::Fill);
                else if (underFrame && name == L"BackgroundStroke") Track(element.Handle, Role::Stroke);
                else if (IsPeekCandidate(type, name)) Track(element.Handle, Role::Peek);
            }
            else if (mutation == Remove)
            {
                std::lock_guard lock(g_mutex);
                g_nodes.erase(element.Handle);
                g_sources.erase(element.Handle);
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
