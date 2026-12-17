using System.Text.Json;
using Prisma.Core.Brightness;
using Prisma.Core.Colors;
using Prisma.Core.Settings;
using Prisma.Core.Taskbar;
using Xunit;

namespace Prisma.Core.Tests;

public class HexColorTests
{
    [Theory]
    [InlineData("#00000000", 0, 0, 0, 0)]
    [InlineData("#FF8000", 255, 128, 0, 255)]
    [InlineData("#f80c", 255, 136, 0, 204)]
    [InlineData("#123", 0x11, 0x22, 0x33, 255)]
    public void Parses(string text, int r, int g, int b, int a)
    {
        Assert.True(HexColor.TryParse(text, out var c));
        Assert.Equal(new HexColor((byte)r, (byte)g, (byte)b, (byte)a), c);
    }

    [Fact]
    public void ToAbgr_OrdersBytes() =>
        Assert.Equal(0x80030201u, new HexColor(1, 2, 3, 0x80).ToAbgr());

    [Fact]
    public void RejectsGarbage() => Assert.False(HexColor.TryParse("#xyz", out _));
}

public class TaskbarConfigTests
{
    private const string UserConfig = """
        // comentario estilo JSONC
        {
          "$schema": "https://TranslucentTB.github.io/settings.schema.json",
          "desktop_appearance": { "accent": "clear", "color": "#00000000", "show_peek": false, "show_line": false, "blur_radius": 9.0 },
          "visible_window_appearance": { "enabled": true, "accent": "clear", "color": "#00000000", "show_peek": true, "show_line": false, "blur_radius": 9.0,
            "rules": { "window_class": {}, "window_title": {}, "process_name": { "Code.exe": { "accent": "acrylic", "color": "#10101080" } } } },
          "maximized_window_appearance": { "enabled": true, "accent": "blur", "color": "#00000000", "show_peek": true, "show_line": false, "blur_radius": 9.0,
            "rules": { "window_class": {}, "window_title": {}, "process_name": {} } },
          "battery_saver_appearance": { "enabled": false, "accent": "opaque", "color": "#00000000" },
          "ignored_windows": { "window_class": [], "window_title": [], "process_name": ["Rainmeter.exe"] },
          "hide_tray": false,
          "verbosity": "warn",
        }
        """;

    private static TaskbarConfig Load() => JsonSerializer.Deserialize<TaskbarConfig>(UserConfig, JsonStore.Options)!;

    [Fact]
    public void LoadsTranslucentTbFormat()
    {
        var cfg = Load();
        Assert.Equal(AccentType.Clear, cfg.DesktopAppearance.Accent);
        Assert.Equal(AccentType.Blur, cfg.MaximizedWindowAppearance.Accent);
        Assert.False(cfg.DesktopAppearance.ShowPeek);
        Assert.Single(cfg.VisibleWindowAppearance.Rules.ProcessName);
        Assert.True(cfg.Extra!.ContainsKey("hide_tray"));
    }

    [Fact]
    public void RoundTripKeepsSnakeCaseAndUnknownKeys()
    {
        var json = JsonStore.Serialize(Load());
        Assert.Contains("\"desktop_appearance\"", json);
        Assert.Contains("\"accent\": \"blur\"", json);
        Assert.Contains("\"hide_tray\"", json);
    }

    private static WindowSnapshot W(string proc, bool max = false, bool fg = false) => new("Cls", "Título", proc, max, fg);

    [Fact]
    public void DesktopWhenNoWindows() =>
        Assert.Equal(TaskbarState.Desktop, TaskbarStateResolver.Resolve(Load(), [], ShellOverlay.None, false).State);

    [Fact]
    public void MaximizedBeatsVisible() =>
        Assert.Equal(TaskbarState.MaximizedWindow,
            TaskbarStateResolver.Resolve(Load(), [W("a.exe"), W("b.exe", max: true)], ShellOverlay.None, false).State);

    [Fact]
    public void StartOverlayWins() =>
        Assert.Equal(TaskbarState.StartOpened,
            TaskbarStateResolver.Resolve(Load(), [W("b.exe", max: true)], ShellOverlay.Start, false).State);

    [Fact]
    public void IgnoredWindowsDoNotCount() =>
        Assert.Equal(TaskbarState.Desktop,
            TaskbarStateResolver.Resolve(Load(), [W("rainmeter.exe")], ShellOverlay.None, false).State);

    [Fact]
    public void ProcessRuleApplies()
    {
        var r = TaskbarStateResolver.Resolve(Load(), [W("code.exe", fg: true)], ShellOverlay.None, false);
        Assert.Equal(AccentType.Acrylic, r.Appearance.Accent);
        Assert.Equal("process_name:Code.exe", r.MatchedRule);
    }
}

public class ColorAndScheduleTests
{
    [Fact]
    public void Hsl() => Assert.Equal("hsl(0, 100%, 50%)", ColorFormats.Get("HSL").Format(new Rgb(255, 0, 0)));

    // 2026-12-07 es lunes.
    private static DateTime Mon(int h, int m = 0) => new(2026, 12, 7, h, m, 0);

    [Fact]
    public void ScheduleWrapsAroundMidnight()
    {
        var entries = new[] { new BrightnessScheduleEntry { Time = "08:00", Preset = "Día" }, new BrightnessScheduleEntry { Time = "20:30", Preset = "Noche" } };
        Assert.Equal("Noche", BrightnessSchedule.ActiveAt(entries, Mon(2))!.Entry.Preset);
        Assert.Equal("Día", BrightnessSchedule.ActiveAt(entries, Mon(12))!.Entry.Preset);
        Assert.Equal("Noche", BrightnessSchedule.ActiveAt(entries, Mon(21))!.Entry.Preset);
    }

    [Fact]
    public void Schedule_RespectsDaysAndDisabled()
    {
        var weekday = new BrightnessScheduleEntry { Time = "08:00", Preset = "Trabajo", Days = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday] };
        var weekend = new BrightnessScheduleEntry { Time = "11:00", Preset = "Finde", Days = [DayOfWeek.Saturday, DayOfWeek.Sunday] };
        var off = new BrightnessScheduleEntry { Time = "09:00", Preset = "Apagado", Enabled = false };
        var all = new[] { weekday, weekend, off };

        Assert.Equal("Trabajo", BrightnessSchedule.ActiveAt(all, Mon(12))!.Entry.Preset);
        // Lunes 07:00: lo último que corrió fue el domingo 11:00.
        var early = BrightnessSchedule.ActiveAt(all, Mon(7))!;
        Assert.Equal("Finde", early.Entry.Preset);
        Assert.Equal(new DateTime(2026, 12, 6, 11, 0, 0), early.At);
        // Viernes 12:00 → próximo: sábado 11:00.
        var next = BrightnessSchedule.NextAfter(all, new DateTime(2026, 12, 11, 12, 0, 0))!;
        Assert.Equal("Finde", next.Entry.Preset);
        Assert.Equal(DayOfWeek.Saturday, next.At.DayOfWeek);
    }

    [Fact]
    public void Schedule_CustomNeedsValues()
    {
        var empty = new BrightnessScheduleEntry { Time = "08:00", Target = ScheduleTarget.Custom };
        Assert.Null(BrightnessSchedule.ActiveAt([empty], Mon(12)));
        empty.PerMonitor["mon-1"] = 40;
        Assert.Same(empty, BrightnessSchedule.ActiveAt([empty], Mon(12))!.Entry);
        Assert.Equal(40, empty.ValueFor("mon-1"));
        Assert.Null(empty.ValueFor("mon-2"));
    }

    [Fact]
    public void MatchPreset_FollowsRealBrightness()
    {
        var day = new BrightnessPreset { Name = "Día", Global = 80 };
        var night = new BrightnessPreset { Name = "Noche", Global = 25, PerMonitor = { ["b"] = 10 } };
        var evening = new BrightnessPreset { Name = "Tarde", Global = 80 };
        var empty = new BrightnessPreset { Name = "Vacío" };
        BrightnessPreset[] all = [empty, day, night, evening];
        static Dictionary<string, int> Now(int a, int b) => new() { ["a"] = a, ["b"] = b };

        Assert.Same(night, BrightnessSchedule.MatchPreset(all, Now(25, 10)));
        Assert.Same(night, BrightnessSchedule.MatchPreset(all, Now(26, 10)));   // redondeo del hardware
        Assert.Null(BrightnessSchedule.MatchPreset(all, Now(25, 40), "Noche")); // ajustado a mano
        Assert.Null(BrightnessSchedule.MatchPreset(all, new Dictionary<string, int>()));
        // Mismos valores: gana el preferido (último aplicado, después el del horario).
        Assert.Same(day, BrightnessSchedule.MatchPreset(all, Now(80, 80)));
        Assert.Same(evening, BrightnessSchedule.MatchPreset(all, Now(80, 80), null, "tarde"));
        Assert.Same(day, BrightnessSchedule.MatchPreset(all, Now(80, 80), "Día", "Tarde"));
    }

    [Fact]
    public void Schedule_OldJsonStillLoads()
    {
        var json = """{ "brightness": { "schedule": [ { "time": "21:30", "preset": "Noche" } ] } }""";
        var s = JsonSerializer.Deserialize<AppSettings>(json, JsonStore.Options)!;
        var e = Assert.Single(s.Brightness.Schedule);
        Assert.True(e.Enabled);
        Assert.Equal(ScheduleTarget.Preset, e.Target);
        Assert.Empty(e.Days);
    }

    [Theory]
    [InlineData(new DayOfWeek[0], "Todos los días")]
    [InlineData(new[] { DayOfWeek.Saturday, DayOfWeek.Sunday }, "Fines de semana")]
    [InlineData(new[] { DayOfWeek.Friday, DayOfWeek.Monday }, "Lun, Vie")]
    public void DescribesDays(DayOfWeek[] days, string expected) => Assert.Equal(expected, BrightnessSchedule.DescribeDays(days));
}

public class AudioRotationTests
{
    private static readonly string[] Three = ["a", "b", "c"];
    private const string Mute = Prisma.Core.Audio.AudioRotation.MuteStepId;

    private static string? Next(IReadOnlyList<string> list, string? current, int dir = 1, bool mute = false, params string[] unavailable) =>
        Prisma.Core.Audio.AudioRotation.Next(list, current, dir, id => !unavailable.Contains(id), mute);

    [Theory]
    [InlineData("a", 1, "b")]
    [InlineData("c", 1, "a")]
    [InlineData("a", -1, "c")]
    [InlineData("b", -1, "a")]
    public void CyclesInBothDirections(string current, int dir, string expected) =>
        Assert.Equal(expected, Next(Three, current, dir));

    [Fact]
    public void UnknownCurrent_GoesToFirstOrLast()
    {
        Assert.Equal("a", Next(Three, "zzz", 1));
        Assert.Equal("c", Next(Three, null, -1));
    }

    [Fact]
    public void SkipsUnavailable() => Assert.Equal("c", Next(Three, "a", 1, false, "b"));

    [Fact]
    public void UnavailableCurrent_AdvancesFromItsPosition() => Assert.Equal("c", Next(Three, "b", 1, false, "b"));

    [Fact]
    public void MuteStep_GoesLastAndWraps()
    {
        Assert.Equal(Mute, Next(Three, "c", 1, mute: true));
        Assert.Equal("a", Next(Three, Mute, 1, mute: true));
        Assert.Equal(Mute, Next(Three, "a", -1, mute: true));
    }

    [Fact]
    public void SingleCandidate_ReturnsItself() => Assert.Equal("a", Next(["a"], "a"));

    [Fact]
    public void NothingAvailable_ReturnsNull() => Assert.Null(Next(Three, "a", 1, false, "a", "b", "c"));

    [Fact]
    public void IsCaseInsensitive() => Assert.Equal("b", Next(Three, "A"));
}

public class AudioSettingsTests
{
    [Fact]
    public void Prune_KeepsOnlyUsefulEntries()
    {
        var s = new AudioSettings();
        s.Playback.Rotation.Add("in-rotation");
        s.GetOrAdd("in-rotation", Prisma.Core.Audio.AudioFlow.Playback, "A");
        s.GetOrAdd("aliased", Prisma.Core.Audio.AudioFlow.Playback, "B").Alias = "Parlantes";
        s.GetOrAdd("useless", Prisma.Core.Audio.AudioFlow.Recording, "C");
        s.Prune();
        Assert.Equal(["in-rotation", "aliased"], s.Devices.Select(d => d.Id));
    }

    [Fact]
    public void RoundTripsThroughJson()
    {
        var app = new AppSettings();
        app.Audio.NotificationPosition = OsdPosition.BottomRight;
        app.Audio.Recording.MuteStep = true;
        var back = JsonSerializer.Deserialize<AppSettings>(JsonStore.Serialize(app), JsonStore.Options)!;
        Assert.Equal(OsdPosition.BottomRight, back.Audio.NotificationPosition);
        Assert.True(back.Audio.Recording.MuteStep);
        Assert.True(back.Audio.SwitchCommunications);
    }
}

public class MixerArrangementTests
{
    private sealed record App(string Key);
    private static readonly App[] Playing = [new("chrome.exe"), new("discord.exe"), new("spotify.exe")];

    [Fact]
    public void AllMode_KeepsEverythingInMain()
    {
        var (main, others) = Prisma.Core.Audio.MixerArrangement.Arrange(Playing, a => a.Key, Prisma.Core.Audio.MixerAppsMode.All, ["spotify.exe"]);
        Assert.Equal(["chrome.exe", "discord.exe", "spotify.exe"], main.Select(s => s.Key));
        Assert.Empty(others);
    }

    [Fact]
    public void PinnedMode_PinsInOrder_PlaceholdersForSilent_RestInOthers()
    {
        var (main, others) = Prisma.Core.Audio.MixerArrangement.Arrange(Playing, a => a.Key, Prisma.Core.Audio.MixerAppsMode.Pinned,
            ["SPOTIFY.exe", "vlc.exe", "chrome.exe"]);
        Assert.Equal(["SPOTIFY.exe", "vlc.exe", "chrome.exe"], main.Select(s => s.Key));
        Assert.Equal([true, false, true], main.Select(s => s.IsPlaying));
        Assert.Equal(["discord.exe"], others.Select(a => a.Key));
    }

    [Fact]
    public void TryPin_StopsAtFive()
    {
        var pins = new List<string> { "a", "b", "c", "d" };
        Assert.True(Prisma.Core.Audio.MixerArrangement.TryPin(pins, "e"));
        Assert.False(Prisma.Core.Audio.MixerArrangement.TryPin(pins, "f"));
        Assert.True(Prisma.Core.Audio.MixerArrangement.TryPin(pins, "A")); // ya estaba
        Assert.Equal(5, pins.Count);
    }

    [Fact]
    public void Move_SwapsNeighbours()
    {
        var pins = new List<string> { "a", "b", "c" };
        Prisma.Core.Audio.MixerArrangement.Move(pins, "c", -1);
        Assert.Equal(["a", "c", "b"], pins);
        Prisma.Core.Audio.MixerArrangement.Move(pins, "a", -1); // ya es el primero
        Assert.Equal(["a", "c", "b"], pins);
    }

    [Theory]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "chrome.exe")]
    [InlineData(@"C:\Users\x\AppData\Local\Discord\app-1.0.9200\Discord.exe", "discord.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\SpotifyAB.SpotifyMusic_1.250.0.0_x64__zpdnekdrzrea0\Spotify.exe", "pkg:spotifyab.spotifymusic_zpdnekdrzrea0")]
    public void AppKey_IsStableAcrossVersions(string path, string expected) =>
        Assert.Equal(expected, Prisma.Core.Audio.AudioAppKey.FromPath(path));

    [Fact]
    public void Remember_ReportsChanges()
    {
        var s = new AudioSettings();
        Assert.True(s.Remember("chrome.exe", "Google Chrome", @"C:\chrome.exe"));
        Assert.False(s.Remember("CHROME.EXE", "Google Chrome", @"C:\chrome.exe"));
        Assert.Single(s.KnownApps);
    }
}

public class CorruptFileTests
{
    [Fact]
    public void BrokenSettingsAreReplacedAndReported()
    {
        var dir = Directory.CreateTempSubdirectory("prisma-test-").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{ esto no es json");
            string? broken = null;
            var settings = JsonStore.LoadOrCreate(path, () => new AppSettings(), onBroken: p => broken = p);
            Assert.NotNull(settings);
            Assert.Equal(path + ".broken", broken);
            Assert.Equal("{ esto no es json", File.ReadAllText(broken!));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void BrokenReportIndexDoesNotStopStartup()
    {
        var dir = Directory.CreateTempSubdirectory("prisma-test-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, ".signatures.json"), "[\"a\", ");
            var store = new Prisma.Core.Diagnostics.ReportStore(dir);
            Assert.True(File.Exists(Path.Combine(dir, ".signatures.json.broken")));
            Assert.True(store.Save(new Prisma.Core.Diagnostics.Report { Kind = "test", Title = "t", Summary = "s" }));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}

public class SunTimesTests
{
    private static TimeZoneInfo Utc(int hours) =>
        TimeZoneInfo.CreateCustomTimeZone($"test{hours}", TimeSpan.FromHours(hours), "test", "test");

    private static void Near(int h, int m, DateTime actual) =>
        Assert.InRange(Math.Abs((actual.TimeOfDay - new TimeSpan(h, m, 0)).TotalMinutes), 0, 4);

    [Fact]
    public void Montevideo()
    {
        var sun = SunTimes.For(new DateOnly(2026, 12, 21), new GeoPoint(-34.9, -56.16), Utc(-3))!.Value;
        Near(5, 29, sun.Sunrise);
        Near(19, 55, sun.Sunset);
    }

    [Fact]
    public void London()
    {
        var sun = SunTimes.For(new DateOnly(2026, 6, 21), new GeoPoint(51.5, -0.13), Utc(1))!.Value;
        Near(4, 43, sun.Sunrise);
        Near(21, 21, sun.Sunset);
    }

    [Fact]
    public void PolarNight() =>
        Assert.Null(SunTimes.For(new DateOnly(2026, 12, 21), new GeoPoint(69.65, 18.96), Utc(1)));

    [Fact]
    public void ScheduleFollowsTheSun()
    {
        var where = new GeoPoint(-34.9, -56.16);
        var sunset = new BrightnessScheduleEntry { Anchor = ScheduleAnchor.Sunset, OffsetMinutes = -30, Preset = "Noche" };
        Assert.False(BrightnessSchedule.IsUsable(sunset)); // sin ubicación no sabe cuándo
        Assert.True(BrightnessSchedule.IsUsable(sunset, where));
        var at = BrightnessSchedule.OccurrenceOn(sunset, new DateOnly(2026, 12, 21), where, Utc(-3))!.Value;
        Near(19, 25, at);
    }
}
