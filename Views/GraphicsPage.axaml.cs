using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VoidUI.Models;
using VoidUI.Services;

namespace VoidUI.Views;

public partial class GraphicsPage : UserControl
{
    // Every option names a real Rust cvar and the value Rust stores for it, so
    // "Save Settings" changes the game instead of only the app.
    private static readonly (string Key, string Panel, string Cvar, string Default,
                             (string Label, string Value)[] Options)[] QualityGroups =
    {
        // Rust's own menu offers Низкое/Среднее/Высокое/Максимальное for this preset,
        // so 0 is Low and there is no "off" step here.
        ("shadows", "ShadowsGroup", "graphicssettings.shadowqualitypreset", "High",
            new[] { ("Low", "0"), ("Medium", "1"), ("High", "2"), ("Ultra", "3") }),
        ("textures", "TexturesGroup", "graphicssettings.globaltexturemipmaplimit", "High",
            new[] { ("Low", "3"), ("Medium", "2"), ("High", "1"), ("Ultra", "0") }),
        ("lighting", "LightingGroup", "graphicssettings.pixellightcount", "High",
            new[] { ("Low", "0"), ("Medium", "1"), ("High", "2"), ("Ultra", "3") }),
        ("trees", "TreeGroup", "tree.quality", "Medium",
            new[] { ("Off", "0"), ("Low", "25"), ("Medium", "50"), ("High", "75") }),
        ("grass", "GrassGroup", "grass.quality", "High",
            new[] { ("Low", "0"), ("Medium", "1"), ("High", "2"), ("Ultra", "3") }),
        // The game's cloud dropdown starts at 1, so 0 is not a selectable step.
        ("clouds", "CloudsGroup", "graphics.volumetric_clouds", "Medium",
            new[] { ("Low", "1"), ("Medium", "2"), ("High", "3"), ("Ultra", "4") }),
        // Rust clamps this one to 0..2, so "High" is 2 rather than a fourth step.
        ("water", "WaterGroup", "water.quality", "Medium",
            new[] { ("Low", "0"), ("Medium", "1"), ("High", "2") }),
        ("antialiasing", "AAGroup", "effects.antialiasing", "SMAA",
            new[] { ("Off", "0"), ("FXAA", "1"), ("SMAA", "2"), ("TSSAA", "3") }),
    };

    private static readonly (string Panel, (string Key, string Label, string Cvar, bool Default,
                                            bool Numeric)[] Items)[] TweakGroups =
    {
        ("TweaksPerformance", new[]
        {
            ("perf_shadow_lod", "Aggressive shadow LOD", "graphics.aggressiveshadowlod", true, false),
            ("perf_hlod", "Hierarchical terrain LOD", "graphics.hlod", true, false),
            ("perf_instancing", "Instanced rendering", "render.instanced_rendering", false, true),
            ("perf_clipmaps", "Terrain clipmap geometry", "terrain.geometryclipmaps", true, false),
        }),
        ("TweaksInterface", new[]
        {
            ("ui_outlines", "Show item outlines", "effects.showoutlines", true, false),
            ("ui_item_preview", "3D item preview in inventory", "inventory.loadoutinventorypreview", true, false),
            ("ui_beltbinds", "Show belt bar binds", "ui.showbeltbarbinds", false, false),
        }),
        ("TweaksAdditional", new[]
        {
            ("fx_bloom", "Bloom", "effects.bloom", false, false),
            ("fx_shafts", "Sun shafts", "effects.shafts", true, false),
            ("fx_ao", "Ambient occlusion", "effects.ao", false, false),
            ("fx_motion_blur", "Motion blur", "effects.motionblur", false, false),
            ("fx_dof", "Depth of field", "graphics.dof", false, false),
            ("fx_vsync", "Vertical sync", "graphics.vsync", false, true),
        }),
        ("TweaksSystem", new[]
        {
            ("sys_background", "Limit FPS in background", "fps.limitinbackground", false, false),
            ("sys_menu", "Limit FPS in menus", "fps.limitinmenu", false, false),
            ("sys_audio", "Advanced audio occlusion", "audio.advancedocclusion", false, false),
            ("sys_presence", "Steam rich presence", "global.richpresence", true, false),
        }),
        ("TweaksGameplay", new[]
        {
            ("play_splatter", "Blood and impact splatter", "global.showblood", true, false),
            ("play_hurtflash", "Damage flash overlay", "effects.hurtoverlay", true, false),
            ("play_deathmarker", "Death marker on compass", "global.showdeathmarkeroncompass", true, false),
        }),
    };

    // Scale turns the slider's own units into the value Rust expects (50..150% -> 0.5..1.5).
    private static readonly (string Key, string Slider, string Readout, string Cvar, string Suffix,
                             double Default, double Scale)[] Sliders =
    {
        ("brightness", "BrightnessSlider", "BrightnessVal", "rgbeffects.brightness", "%", 100, 0.01),
        ("draw_distance", "ContrastSlider", "ContrastVal", "graphics.drawdistance", "m", 1250, 1),
        ("fps_limit", "SaturationSlider", "SaturationVal", "fps.limit", " fps", 80, 1),
        ("fov", "FOVSlider", "FOVVal", "graphics.fov", "", 90, 1),
        ("render_scale", "RenderScaleSlider", "RenderScaleVal", "graphics.renderscale", "%", 86, 0.01),
    };

    private static readonly Dictionary<string, Dictionary<string, string>> Presets = new()
    {
        ["low"] = new()
        {
            ["shadows"] = "Off", ["textures"] = "Low", ["lighting"] = "Low", ["trees"] = "Off",
            ["grass"] = "Low", ["clouds"] = "Low", ["water"] = "Low", ["antialiasing"] = "Off",
        },
        ["medium"] = new()
        {
            ["shadows"] = "Low", ["textures"] = "Medium", ["lighting"] = "Medium", ["trees"] = "Low",
            ["grass"] = "Medium", ["clouds"] = "Low", ["water"] = "Medium", ["antialiasing"] = "FAA",
        },
        ["high"] = new()
        {
            ["shadows"] = "High", ["textures"] = "High", ["lighting"] = "High", ["trees"] = "Medium",
            ["grass"] = "High", ["clouds"] = "Medium", ["water"] = "High", ["antialiasing"] = "FAA",
        },
        ["ultra"] = new()
        {
            ["shadows"] = "High", ["textures"] = "Ultra", ["lighting"] = "Ultra", ["trees"] = "High",
            ["grass"] = "Ultra", ["clouds"] = "High", ["water"] = "High", ["antialiasing"] = "DLAA",
        },
    };

    private readonly SettingsService? _settings;
    private readonly RustConfigService? _rust;
    private readonly Dictionary<string, string> _quality = new();
    private readonly Dictionary<string, bool> _tweaks = new();
    private readonly Dictionary<string, List<Button>> _qualityButtons = new();
    private readonly Dictionary<string, (Border Track, Ellipse Knob)> _tweakSwitches = new();
    private readonly HashSet<Slider> _wiredSliders = new();

    public GraphicsPage(SettingsService? settings = null, RustConfigService? rust = null)
    {
        _settings = settings;
        _rust = rust;
        InitializeComponent();
        Loaded += (_, _) => Build();
    }

    // The stored brush instance, not a copy: ApplyTheme mutates these in place, so
    // handing out the resource itself keeps code-built text on the active palette.
    private static IBrush Brush(string key) =>
        Application.Current?.Resources.TryGetResource(key, null, out var found) is true && found is IBrush b
            ? b
            : Brushes.Gray;

    private void Build()
    {
        LoadSaved();
        BuildQualityGroups();
        BuildTweaks();
        BuildSliders();
        BuildPresets();
        BuildSaveButtons();
    }

    // Defaults, then what the app remembered, then what the game file actually says —
    // client.cfg wins because Rust rewrites it every time the game closes.
    private void LoadSaved()
    {
        var saved = _settings?.GetSettings().Graphics;
        var cfg = _rust?.Read(AllCvarNames()) ?? new Dictionary<string, string>();

        foreach (var (key, _, cvar, def, options) in QualityGroups)
        {
            var label = saved?.Quality.TryGetValue(key, out var q) == true ? q : def;
            if (cfg.TryGetValue(cvar, out var fromGame)) label = MatchOption(options, fromGame) ?? label;
            _quality[key] = options.Any(o => o.Label == label) ? label : def;
        }

        foreach (var (_, items) in TweakGroups)
            foreach (var (key, _, cvar, def, numeric) in items)
            {
                var on = saved?.Tweaks.TryGetValue(key, out var t) == true ? t : def;
                if (cfg.TryGetValue(cvar, out var fromGame)) on = ReadBool(fromGame, def, numeric);
                _tweaks[key] = on;
            }
    }

    private static string? MatchOption((string Label, string Value)[] options, string cfgValue) =>
        options.FirstOrDefault(o => o.Value.Equals(cfgValue, StringComparison.OrdinalIgnoreCase)).Label;

    private static bool ReadBool(string cfgValue, bool def, bool numeric)
    {
        if (numeric) return cfgValue != "0";
        return cfgValue.Equals("True", StringComparison.OrdinalIgnoreCase) ||
               (bool.TryParse(cfgValue, out var parsed) ? parsed : def);
    }

    private static List<string> AllCvarNames() =>
        QualityGroups.Select(g => g.Cvar)
            .Concat(TweakGroups.SelectMany(g => g.Items.Select(i => i.Cvar)))
            .Concat(Sliders.Select(s => s.Cvar))
            .ToList();

    // ── quality segments ────────────────────────────────────────────────────

    private void BuildQualityGroups()
    {
        foreach (var (key, panelName, _, _, options) in QualityGroups)
        {
            if (this.FindControl<StackPanel>(panelName) is not { } panel) continue;

            panel.Children.Clear();
            _qualityButtons[key] = new List<Button>();

            foreach (var (label, _) in options)
            {
                var btn = new Button
                {
                    Content = label,
                    MinWidth = 64,
                    Height = 30,
                    Tag = label,
                };
                btn.Classes.Add("pill");
                btn.Click += (_, _) => SetQuality(key, label);
                panel.Children.Add(btn);
                _qualityButtons[key].Add(btn);
            }
        }

        foreach (var (key, _, _, _, _) in QualityGroups)
            RefreshQuality(key);
    }

    private void SetQuality(string key, string option)
    {
        _quality[key] = option;
        RefreshQuality(key);
    }

    private void RefreshQuality(string key)
    {
        if (!_qualityButtons.TryGetValue(key, out var buttons)) return;

        foreach (var btn in buttons)
        {
            var active = (string?)btn.Tag == _quality[key];
            if (active) btn.Classes.Add("active");
            else btn.Classes.Remove("active");
        }
    }

    // ── performance tweaks ──────────────────────────────────────────────────

    private void BuildTweaks()
    {
        foreach (var (panelName, items) in TweakGroups)
        {
            if (this.FindControl<StackPanel>(panelName) is not { } panel) continue;

            panel.Children.Clear();
            foreach (var (key, label, _, _, _) in items)
                panel.Children.Add(BuildTweakRow(key, label));
        }
    }

    private Control BuildTweakRow(string key, string label)
    {
        var knob = new Ellipse();
        var track = new Border();
        track.Classes.Add("toggle");
        track.Child = knob;

        var text = new TextBlock
        {
            Text = label,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.Foreground = Brush("TextSecondary");

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(text);
        Grid.SetColumn(track, 1);
        row.Children.Add(track);

        void Toggle()
        {
            _tweaks[key] = !_tweaks[key];
            RefreshTweak(key);
        }

        row.PointerPressed += (_, _) => Toggle();
        _tweakSwitches[key] = (track, knob);
        RefreshTweak(key);
        return row;
    }

    private void RefreshTweak(string key)
    {
        if (!_tweakSwitches.TryGetValue(key, out var sw)) return;

        var on = _tweaks[key];
        if (on) sw.Track.Classes.Add("on");
        else sw.Track.Classes.Remove("on");

        // The knob position is a local value on purpose: the .on style setter can never
        // beat it, so the switch stays correct whether or not the class made it through.
        sw.Knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        sw.Knob.Margin = on ? new Thickness(0, 0, 3, 0) : new Thickness(3, 0, 0, 0);
    }

    // ── sliders ─────────────────────────────────────────────────────────────

    private void BuildSliders()
    {
        var saved = _settings?.GetSettings().Graphics;
        var cfg = _rust?.Read(Sliders.Select(s => s.Cvar).ToList()) ?? new Dictionary<string, string>();

        foreach (var (key, sliderName, readoutName, cvar, suffix, def, scale) in Sliders)
        {
            if (this.FindControl<Slider>(sliderName) is not { } slider) continue;
            var readout = this.FindControl<TextBlock>(readoutName);

            var value = def;
            if (saved?.Sliders.TryGetValue(key, out var remembered) == true) value = remembered;
            if (cfg.TryGetValue(cvar, out var fromGame) &&
                double.TryParse(fromGame, CultureInfo.InvariantCulture, out var gameValue))
                value = gameValue / scale;

            slider.Value = value >= slider.Minimum && value <= slider.Maximum ? value : def;

            if (readout != null) readout.Text = Readout(slider.Value, suffix);
            if (_wiredSliders.Add(slider))
                slider.PropertyChanged += (_, e) =>
                {
                    if (e.Property == Slider.ValueProperty && readout != null)
                        readout.Text = Readout(slider.Value, suffix);
                };
        }
    }

    private static string Readout(double value, string suffix) =>
        suffix == "" ? ((int)System.Math.Round(value)).ToString()
                     : $"{(int)System.Math.Round(value)}{suffix}";

    // ── presets ─────────────────────────────────────────────────────────────

    private void BuildPresets()
    {
        foreach (var name in new[] { "PresetLow", "PresetMedium", "PresetHigh", "PresetUltra" })
        {
            if (this.FindControl<Button>(name) is not { } btn) continue;
            btn.Click += (_, _) => ApplyPreset(btn.Tag as string);
        }
    }

    private void ApplyPreset(string? tag)
    {
        if (tag == null || !Presets.TryGetValue(tag, out var preset)) return;

        foreach (var (key, _, _, _, _) in QualityGroups)
        {
            if (preset.TryGetValue(key, out var option)) _quality[key] = option;
            RefreshQuality(key);
        }
    }

    // ── save / restore ──────────────────────────────────────────────────────

    private void BuildSaveButtons()
    {
        if (this.FindControl<Button>("SaveBtn") is { } save) save.Click += (_, _) => Save();
        if (this.FindControl<Button>("RestoreBtn") is { } restore) restore.Click += (_, _) => RestoreBackup();
    }

    private DispatcherTimer? _msgTimer;

    private void ShowMsg(string msg)
    {
        if (this.FindControl<TextBlock>("GraphicsMsg") is not { } tb) return;
        tb.Text = msg;
        tb.IsVisible = true;

        // Reused timer: a fresh one per call lets a stale tick hide the new message.
        _msgTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _msgTimer.Stop();
        _msgTimer.Tick -= HideMsg;
        _msgTimer.Tick += HideMsg;
        _msgTimer.Start();
    }

    private void HideMsg(object? sender, EventArgs e)
    {
        if (this.FindControl<TextBlock>("GraphicsMsg") is { } tb) tb.IsVisible = false;
    }

    // The cvars Rust will actually read, in the shape client.cfg stores them.
    private Dictionary<string, string> CollectCvars()
    {
        var cvars = new Dictionary<string, string>();

        foreach (var (key, _, cvar, _, options) in QualityGroups)
            if (_quality.TryGetValue(key, out var label))
                cvars[cvar] = options.FirstOrDefault(o => o.Label == label).Value ?? options[0].Value;

        foreach (var (_, items) in TweakGroups)
            foreach (var (key, _, cvar, _, numeric) in items)
                cvars[cvar] = numeric ? (_tweaks[key] ? "1" : "0") : (_tweaks[key] ? "True" : "False");

        foreach (var (_, sliderName, _, cvar, _, _, scale) in Sliders)
            if (this.FindControl<Slider>(sliderName) is { } slider)
                cvars[cvar] = RustConfigService.Num(slider.Value * scale);

        return cvars;
    }

    private void Save()
    {
        var cvars = CollectCvars();

        if (_settings != null)
        {
            var app = _settings.GetSettings();
            app.Graphics.Quality = new Dictionary<string, string>(_quality);
            app.Graphics.Tweaks = new Dictionary<string, bool>(_tweaks);
            app.Graphics.Sliders = new Dictionary<string, double>();

            foreach (var (key, sliderName, _, _, _, _, _) in Sliders)
                if (this.FindControl<Slider>(sliderName) is { } slider)
                    app.Graphics.Sliders[key] = slider.Value;

            _settings.Save(app);
        }

        ShowMsg(_rust?.Apply(cvars) ?? "Saved");
    }

    private void RestoreBackup()
    {
        var error = _rust?.RestoreBackup();
        ShowMsg(error ?? "client.cfg restored");
        if (error == null) Reload();
    }

    private void Reload()
    {
        LoadSaved();

        foreach (var (key, _, _, _, _) in QualityGroups) RefreshQuality(key);
        foreach (var (_, items) in TweakGroups)
            foreach (var (key, _, _, _, _) in items) RefreshTweak(key);

        BuildSliders();
    }
}
