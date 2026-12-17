using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Prisma.App.Audio;
using Prisma.App.Services;
using Prisma.Core.Audio;
using Prisma.Core.Settings;

namespace Prisma.App.UI.Pages;

public partial class AudioPage : UserControl
{
    private static AppServices S => App.Services;
    private static AudioSettings A => S.Settings.App.Audio;
    private sealed record Option<T>(string Label, T Value);

    private AudioFlow _flow = AudioFlow.Playback;
    private bool _ready;

    public AudioPage()
    {
        InitializeComponent();
        DataContext = A;
        IconStyleCombo.ItemsSource = new[]
        {
            new Option<OsdIconStyle>("Prisma (Fluent)", OsdIconStyle.Fluent),
            new Option<OsdIconStyle>(L.T("Windows (panel de sonido)"), OsdIconStyle.System),
        };
        PositionCombo.ItemsSource = new[]
        {
            new Option<OsdPosition>(L.T("Arriba al centro"), OsdPosition.TopCenter),
            new Option<OsdPosition>(L.T("Abajo al centro"), OsdPosition.BottomCenter),
            new Option<OsdPosition>(L.T("Arriba a la izquierda"), OsdPosition.TopLeft),
            new Option<OsdPosition>(L.T("Arriba a la derecha"), OsdPosition.TopRight),
            new Option<OsdPosition>(L.T("Abajo a la izquierda"), OsdPosition.BottomLeft),
            new Option<OsdPosition>(L.T("Abajo a la derecha"), OsdPosition.BottomRight),
        };

        MixerModeCombo.ItemsSource = new[]
        {
            new Option<MixerAppsMode>(L.T("Todas"), MixerAppsMode.All),
            new Option<MixerAppsMode>(L.T("Solo las elegidas (hasta 5)"), MixerAppsMode.Pinned),
        };

        Loaded += (_, _) =>
        {
            S.Mixer.CollectKnownApps(); // que aparezcan las que están sonando ahora
            RebuildApps();
            S.Audio.DevicesChanged += Rebuild;
            S.Audio.DefaultChanged += Rebuild;
            _ready = true;
            ApplyFlow();
        };
        Unloaded += (_, _) =>
        {
            S.Audio.DevicesChanged -= Rebuild;
            S.Audio.DefaultChanged -= Rebuild;
            A.Prune();
        };
    }

    private void Flow_Checked(object sender, RoutedEventArgs e)
    {
        _flow = RecordingTab?.IsChecked == true ? AudioFlow.Recording : AudioFlow.Playback;
        if (_ready) ApplyFlow();
    }

    private void ApplyFlow()
    {
        var playback = _flow == AudioFlow.Playback;
        FlowPanel.DataContext = A.For(_flow);
        HotkeysHeader.Text = playback ? L.T("Atajos de reproducción") : L.T("Atajos de grabación");
        MuteRow.Title = playback ? L.T("Paso «Silencio» en la rotación") : L.T("Paso «Micrófono silenciado» en la rotación");
        MuteRow.Icon = AudioIcons.Glyph(null, _flow);
        Rebuild();
    }

    private void Rebuild()
    {
        var rotation = A.For(_flow).Rotation;
        var devices = S.Audio.Devices.Where(d => d.Flow == _flow).ToList();

        var selected = rotation
            .Select(id => devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)))
            .OfType<AudioDevice>()
            .Select((d, i) => new DeviceRow(d, this) { CanMoveUp = i > 0 })
            .ToList();
        if (selected.Count > 0) selected[^1].CanMoveDown = false;

        var rest = devices.Where(d => !S.Audio.InRotation(_flow, d.Id)).ToList();
        var connected = rest.Where(d => d.IsActive).Select(d => new DeviceRow(d, this)).ToList();
        var disconnected = rest.Where(d => !d.IsActive).Select(d => new DeviceRow(d, this)).ToList();

        SelectedList.ItemsSource = selected;
        ConnectedList.ItemsSource = connected;
        DisconnectedList.ItemsSource = disconnected;
        NoSelected.Visibility = selected.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ConnectedHeader.Visibility = connected.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DisconnectedHeader.Visibility = disconnected.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ acciones

    private void Refresh_Click(object sender, RoutedEventArgs e) => S.Audio.Refresh();

    private void Rebuild_Click(object sender, RoutedEventArgs e) => Rebuild();

    private void IconStyle_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) Dispatcher.BeginInvoke(Rebuild); // después de que el binding actualice IconStyle
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) => Move(sender, -1);
    private void MoveDown_Click(object sender, RoutedEventArgs e) => Move(sender, +1);

    private void Move(object sender, int delta)
    {
        if (((FrameworkElement)sender).DataContext is not DeviceRow row) return;
        var rotation = A.For(_flow).Rotation;
        var i = rotation.FindIndex(id => string.Equals(id, row.Id, StringComparison.OrdinalIgnoreCase));
        var j = i + delta;
        if (i < 0 || j < 0 || j >= rotation.Count) return;
        (rotation[i], rotation[j]) = (rotation[j], rotation[i]);
        Rebuild();
    }

    private void Use_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is DeviceRow row) S.Audio.SwitchTo(row.Id, AudioSwitchSource.Settings);
    }

    private void TestToast_Click(object sender, RoutedEventArgs e)
    {
        var device = S.Audio.Default(_flow);
        S.DeviceToast.Show(new AudioSwitchInfo(_flow, device, AudioSwitchSource.Settings),
            device is null ? "" : S.Audio.DisplayName(device), A);
    }

    internal void SetSelected(DeviceRow row, bool selected)
    {
        var rotation = A.For(_flow).Rotation;
        rotation.RemoveAll(id => string.Equals(id, row.Id, StringComparison.OrdinalIgnoreCase));
        if (selected)
        {
            rotation.Add(row.Id);
            A.GetOrAdd(row.Id, _flow, row.Device.Name);
        }
        // Después del clic: reconstruir la lista dentro del handler del CheckBox lo rompe.
        Dispatcher.BeginInvoke(Rebuild);
    }

    // ------------------------------------------------------------------ apps elegidas (mezclador)

    private void MixerMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) Dispatcher.BeginInvoke(RebuildApps);
    }

    private void RebuildApps()
    {
        var pinned = A.PinnedApps;
        var rows = new List<KnownAppRow>();
        for (var i = 0; i < pinned.Count; i++)
        {
            var app = A.FindApp(pinned[i]) ?? new KnownAudioApp { Key = pinned[i], Name = pinned[i] };
            rows.Add(new KnownAppRow(app, this, pinned: true) { CanMoveUp = i > 0, CanMoveDown = i < pinned.Count - 1 });
        }
        rows.AddRange(A.KnownApps
            .Where(a => !MixerArrangement.IsPinned(pinned, a.Key))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new KnownAppRow(a, this, pinned: false)));

        KnownAppsList.ItemsSource = rows;
        NoKnownApps.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PinCounter.Text = L.F("{0} de {1}", pinned.Count, MixerArrangement.MaxPinned);
        PinCounter.Foreground = (Brush)FindResource(pinned.Count >= MixerArrangement.MaxPinned ? "Warn" : "TextSecondary");
        PinnedPanel.Opacity = A.MixerApps == MixerAppsMode.Pinned ? 1 : 0.55;
        PinnedPanel.ToolTip = A.MixerApps == MixerAppsMode.Pinned ? null : L.T("Se usan con «Apps en el panel: Solo las elegidas».");
    }

    internal void SetPinned(string key, bool pin)
    {
        if (pin)
        {
            if (!MixerArrangement.TryPin(A.PinnedApps, key))
                S.Osd.ShowMessage("\uE7BA", L.F("Ya hay {0} apps elegidas. Quitá una para agregar otra.", MixerArrangement.MaxPinned));
        }
        else MixerArrangement.Unpin(A.PinnedApps, key);
        Dispatcher.BeginInvoke(RebuildApps);
    }

    private void PinUp_Click(object sender, RoutedEventArgs e) => MovePin(sender, -1);
    private void PinDown_Click(object sender, RoutedEventArgs e) => MovePin(sender, +1);

    private void MovePin(object sender, int delta)
    {
        if (((FrameworkElement)sender).DataContext is not KnownAppRow row) return;
        MixerArrangement.Move(A.PinnedApps, row.Key, delta);
        RebuildApps();
    }

    private void ForgetApp_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not KnownAppRow row) return;
        MixerArrangement.Unpin(A.PinnedApps, row.Key);
        A.KnownApps.RemoveAll(a => string.Equals(a.Key, row.Key, StringComparison.OrdinalIgnoreCase));
        RebuildApps();
    }

    internal sealed class KnownAppRow
    {
        private readonly AudioPage _page;
        private readonly bool _pinned;

        public KnownAppRow(KnownAudioApp app, AudioPage page, bool pinned)
        {
            _page = page;
            _pinned = pinned;
            Key = app.Key;
            Name = app.Name;
            Subtitle = app.Path ?? app.Key;
            Icon = app.Path is null ? null : AudioIcons.FromIconPath(app.Path + ",0", 32);
        }

        public string Key { get; }
        public string Name { get; }
        public string Subtitle { get; }
        public ImageSource? Icon { get; }
        public bool HasIcon => Icon is not null;
        public bool CanMoveUp { get; init; }
        public bool CanMoveDown { get; init; }
        public bool CanToggle => _pinned || A.PinnedApps.Count < MixerArrangement.MaxPinned;
        public string ToggleHint => CanToggle ? L.T("Mostrar en el panel") : L.T("Ya hay 5 apps elegidas. Quitá una para agregar otra.");

        public bool IsPinned
        {
            get => _pinned;
            set => _page.SetPinned(Key, value);
        }
    }

    // ------------------------------------------------------------------ fila

    internal sealed class DeviceRow : INotifyPropertyChanged
    {
        private readonly AudioPage _page;

        public DeviceRow(AudioDevice device, AudioPage page)
        {
            Device = device;
            _page = page;
            IsDefault = string.Equals(S.Audio.DefaultId(device.Flow), device.Id, StringComparison.OrdinalIgnoreCase) &&
                        !S.Audio.IsMuteStepActive(device.Flow);
            SystemIcon = A.IconStyle == OsdIconStyle.System ? AudioIcons.SystemIcon(device, 32) : null;
        }

        public AudioDevice Device { get; }
        public string Id => Device.Id;
        public string Glyph => AudioIcons.Glyph(Device, Device.Flow);
        public ImageSource? SystemIcon { get; }
        public bool HasSystemIcon => SystemIcon is not null;
        public double IconOpacity => Device.IsActive ? 1 : 0.5;
        public bool IsDefault { get; }
        public bool CanMoveUp { get; set; }
        public bool CanMoveDown { get; set; } = true;
        public bool ShowHotkey => A.EnableDirectHotkeys;

        private AudioDeviceEntry? Entry => A.Find(Device.Id);

        public string Title => Entry?.Alias is { Length: > 0 } alias ? alias : Device.Name;

        public string Subtitle
        {
            get
            {
                var parts = new List<string>();
                if (Entry?.Alias is { Length: > 0 }) parts.Add(Device.Name);
                if (!Device.IsMissing) parts.Add(AudioIcons.Kind(Device));
                if (!Device.IsActive) parts.Add(Device.StateLabel);
                return string.Join(" · ", parts);
            }
        }

        public bool IsSelected
        {
            get => S.Audio.InRotation(Device.Flow, Device.Id);
            set => _page.SetSelected(this, value);
        }

        public string? Alias
        {
            get => Entry?.Alias;
            set
            {
                var v = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
                if (v == Entry?.Alias) return;
                A.GetOrAdd(Device.Id, Device.Flow, Device.Name).Alias = v;
                Raise(nameof(Alias)); Raise(nameof(HasAlias)); Raise(nameof(Title)); Raise(nameof(Subtitle));
            }
        }

        public bool HasAlias => !string.IsNullOrEmpty(Entry?.Alias);

        public string? Hotkey
        {
            get => Entry?.Hotkey;
            set
            {
                if (value == Entry?.Hotkey) return;
                A.GetOrAdd(Device.Id, Device.Flow, Device.Name).Hotkey = value;
                Raise(nameof(Hotkey));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
