using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Network;
using Weltgleis.Core.Signalling;
using Weltgleis.Core.Terrain;
using Weltgleis.Game.Style;
using Weltgleis.Geo;
using Weltgleis.Geo.Packs;
using Signal = Weltgleis.Core.Signalling.Signal;

namespace Weltgleis.Game;

/// <summary>The controls beside the picture of the editor.</summary>
internal partial class EditorPanel : CanvasLayer
{
    private const float Width = 470;
    private static readonly string[] LicenseNames = ["CC BY-SA 4.0 (name you, share alike)", "CC BY 4.0 (name you)", "CC0 (no conditions)"];
    // Only for this run of the game, never on the disk.
    private static string? _token;

    private readonly Editor _editor;
    private readonly Library _library;
    private readonly Label _name = new() { ClipText = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly HBoxContainer _tools = new();
    private readonly VBoxContainer _body = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _hint = new() { HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private readonly Label _state = new();
    private readonly Button _undo, _redo;
    private readonly JobBar _job = new();
    private bool _sharing;
    private string _message = "";
    private double _messageUntil;
    private string? _sent;

    public EditorPanel(Editor editor, Library library)
    {
        (_editor, _library) = (editor, library);
        Styles = Library.LoadStationStyles();
        _undo = Press("Undo", editor.Undo);
        _redo = Press("Redo", editor.Redo);
    }

    public IReadOnlyList<StationStyle> Styles { get; }

    public override void _Ready()
    {
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop, Theme = DesignTheme.Compact(Design.Colour) };
        AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.LeftWide);
        panel.CustomMinimumSize = new Vector2(Width, 0);
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride($"margin_{side}", 4);
        panel.AddChild(margin);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        margin.AddChild(column);

        _name.ThemeTypeVariation = DesignTheme.Heading;
        _name.AddThemeFontSizeOverride("font_size", 26);
        column.AddChild(_name);
        foreach (var (text, tool) in new[] { ("1 Select", Editor.Tool.Select), ("2 Place", Editor.Tool.Place), ("3 Ground", Editor.Tool.Ground), ("4 Remove", Editor.Tool.Clear) })
        {
            var button = Press(text, () =>
            {
                _sharing = false;
                _editor.Choose(tool);
            });
            button.ToggleMode = true;
            button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            (button.ClipText, button.CustomMinimumSize) = (false, new Vector2(0, 50));
            button.AddThemeFontSizeOverride("font_size", 18);
            _tools.AddChild(button);
        }
        _tools.AddThemeConstantOverride("separation", 6);
        column.AddChild(_tools);
        column.AddChild(new HSeparator());
        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.AddChild(_body);
        column.AddChild(scroll);
        column.AddChild(new HSeparator());
        column.AddChild(_state);
        var source = Text(_editor.Route.World.Network.Attribution);
        source.AddThemeFontSizeOverride("font_size", 14);
        column.AddChild(source);

        var go = new OptionButton { FitToLongestItem = false, FocusMode = Control.FocusModeEnum.None, Text = "Go to a station", ThemeTypeVariation = DesignTheme.Small };
        var stations = _editor.Route.World.Network.Stations.DistinctBy(s => s.Name).OrderBy(s => s.Name, StringComparer.CurrentCulture).ToList();
        foreach (var station in stations) go.AddItem(station.Name);
        go.Selected = -1;
        go.Text = "Go to a station";
        go.ItemSelected += i =>
        {
            _editor.GoTo(new(stations[(int)i].X, stations[(int)i].Z));
            go.Selected = -1;
            go.Text = "Go to a station";
        };
        column.AddChild(go);
        column.AddChild(Row(_undo, _redo));
        column.AddChild(Row(Press("Share ...", () =>
        {
            _sharing = !_sharing;
            _editor.Save();
            Refresh();
        }), Press("Drive", () => _editor.Go(_editor.Drive), DesignTheme.Go), Press("Main menu", () => _editor.Go(_editor.Leave))));

        // Over the world it looks the same in both appearances.
        _hint.AddThemeColorOverride("font_color", Colors.White);
        _hint.AddThemeColorOverride("font_outline_color", Colors.Black);
        _hint.AddThemeConstantOverride("outline_size", 5);
        AddChild(_hint);
        _hint.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        (_hint.OffsetLeft, _hint.OffsetTop, _hint.OffsetBottom) = (Width + 20, -64, -12);
        _job.Finished += _ => Refresh();
        Refresh();
    }

    /// <summary>Tells the player something for a few seconds.</summary>
    public void Say(string text) => (_message, _messageUntil) = (text, Time.GetTicksMsec() + 5000);

    public void Status(bool busy)
    {
        _state.Text = _editor.Pack is not { } pack ? ""
            : $"{pack.Changes.Objects.Length} things, {pack.Changes.Ground.Length + pack.Changes.Clear.Length + pack.Changes.Signals.Count} other changes{(busy ? ", drawing ..." : "")}";
        (_undo.Disabled, _redo.Disabled) = (!_editor.CanUndo, !_editor.CanRedo);
        _hint.Text = Time.GetTicksMsec() < _messageUntil ? _message : Hint();
    }

    private string Hint()
    {
        const string fly = "Right mouse button looks around, W A S D fly, E Q up and down, Shift fast, wheel forward";
        if (_editor.Pack is null) return fly;
        return _editor.Current switch
        {
            Editor.Tool.Place when _editor.Template is { } t && ObjectCatalog.Find(t.Kind) is { } kind => kind.Shape switch
            {
                ObjectShape.Point => "Click to place it. R turns it by 15°, T by 1°, Shift the other way. Esc to stop.",
                ObjectShape.Line => "Click the start and the end. Beside a track it follows the rails; elsewhere click more points and press Enter.",
                _ => "Click the corners, then press Enter.",
            },
            Editor.Tool.Place => "Choose what to place.",
            Editor.Tool.Ground => "Hold the left mouse button and paint. Ctrl + wheel changes the size.",
            Editor.Tool.Clear => "Click to clear the circle. Ctrl + wheel changes the size.",
            _ when _editor.Selected is not null => "Drag it to move it. R T turn, Page up and down lift, Ctrl+D copies, Del deletes.",
            _ => $"Click something to change it. {fly}",
        };
    }

    // ---- Content

    public void Refresh()
    {
        if (!IsNodeReady()) return;
        foreach (var child in _body.GetChildren())
        {
            _body.RemoveChild(child);
            // The bar for jobs is used again.
            if (child != _job) child.QueueFree();
        }
        _name.Text = _editor.Pack?.Info.Name ?? "Editor";
        for (var i = 0; i < _tools.GetChildCount(); i++) _tools.GetChild<Button>(i).SetPressedNoSignal(!_sharing && (int)_editor.Current == i);
        _tools.Visible = _editor.Pack is not null;
        if (_editor.Pack is null) ShowPacks();
        else if (_sharing) ShowSharing();
        else if (_editor.Current == Editor.Tool.Place) ShowCatalog();
        else if (_editor.Current == Editor.Tool.Ground) ShowBrush();
        else if (_editor.Current == Editor.Tool.Clear) ShowClear();
        else ShowSelection();
    }

    private void Put(params Control[] controls)
    {
        foreach (var control in controls) _body.AddChild(control);
    }

    private void ShowPacks()
    {
        Put(Text("A pack holds your changes to one place, such as a station. Others can download it once you have shared it."));
        // Most likely it is about the station that the camera is at.
        var station = _editor.NearestStation() ?? _editor.Route.World.Network.From;
        var name = new LineEdit { Text = station, MaxLength = 60 };
        void Create()
        {
            if (name.Text.Trim().Length == 0) return;
            Try(() => _editor.Open(_library.Packs.Create(name.Text)));
        }
        name.TextSubmitted += _ => Create();
        Put(Head("Start a new one"), Text("Name of the place"), name, Press("Start", Create, DesignTheme.Go));

        var line = PackStore.LineOf(_editor.Route.World.Network);
        var own = _library.Packs.Own();
        var here = own.Where(p => p.Changes.IsEmpty || _editor.Route.Packs.Any(v => v.Pack.Info.Id == p.Info.Id)).ToList();
        if (here.Count > 0) Put(Head("Go on with yours"));
        foreach (var pack in here) Put(Press(pack.Info.Name, () => _editor.Open(pack)));
        var others = _library.Packs.Installed().Where(e => own.All(p => p.Info.Id != e.Id) && PackStore.Touches(e, line)).ToList();
        if (others.Count > 0) Put(Head("Improve one from others"));
        foreach (var entry in others) Put(Press($"{entry.Name} by {string.Join(", ", entry.Authors)}", () => Try(() => _editor.Open(_library.Packs.Copy(entry.Id)))));
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException or ArgumentException)
        {
            Say(e.Message);
        }
    }

    // ---- Placing

    private void ShowCatalog()
    {
        var kinds = new OptionButton { FitToLongestItem = false, ThemeTypeVariation = DesignTheme.Small, ClipText = true, FocusMode = Control.FocusModeEnum.None };
        var popup = kinds.GetPopup();
        var list = ObjectCatalog.All.ToList();
        foreach (var group in list.GroupBy(k => k.Group))
        {
            kinds.AddSeparator(group.Key);
            foreach (var kind in group) kinds.AddItem(kind.Name, list.IndexOf(kind));
        }
        kinds.Selected = _editor.Template is { } chosen ? kinds.GetItemIndex(list.FindIndex(k => k.Id == chosen.Kind)) : -1;
        if (kinds.Selected < 0) kinds.Text = "Choose something";
        kinds.ItemSelected += i =>
        {
            var kind = list[kinds.GetItemId((int)i)];
            _editor.Take(new PackObject
            {
                Kind = kind.Id,
                Up = kind.Numbers.FirstOrDefault(n => n.Field == ObjectField.Up)?.Default ?? 0,
                Tags = kind.Id == ObjectCatalog.Signal ? new() : null,
                Surface = kind.HasSurface && kind.Id == "road" ? RoadSurface.Asphalt : null,
                // The sign of a station usually has the name that the pack has.
                Text = kind.Id == "sign" ? _editor.Pack!.Info.Name : null,
            });
            Refresh();
        };
        Put(kinds);
        if (_editor.Template is not { } template) return;
        if (ObjectCatalog.Find(template.Kind) is { Shape: ObjectShape.Line, Id: not ("road" or "hedge") })
        {
            var follow = new CheckBox { Text = "Follow the track", ButtonPressed = _editor.FollowTrack, FocusMode = Control.FocusModeEnum.None };
            follow.Toggled += on => _editor.FollowTrack = on;
            Put(follow);
        }
        Fields(() => _editor.Template!, (next, _) => _editor.Take(next));
    }

    /// <summary>The properties of a thing.</summary>
    /// <param name="change">Takes the new version and a name for what was changed.</param>
    private void Fields(Func<PackObject> thing, Action<PackObject, string> change)
    {
        var kind = ObjectCatalog.Find(thing().Kind)!;
        foreach (var number in kind.Numbers)
        {
            var name = number.Field switch
            {
                ObjectField.Up => kind.Id is "platform" ? "Height above the rails" : "Raised by",
                ObjectField.Depth => "Depth",
                ObjectField.Roof => "Height of the roof",
                ObjectField.Scale => "Size",
                var field => field.ToString(),
            };
            Put(Number(name, number.Field == ObjectField.Scale ? "x" : "m", kind.Number(thing(), number.Field), number.Min, number.Max,
                value => change(ObjectCatalog.With(thing(), number.Field, value), number.Field.ToString())));
        }
        if (kind.Text is not null)
        {
            var text = new LineEdit { Text = thing().Text ?? kind.Text, MaxLength = 60, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            text.TextChanged += value => change(thing() with { Text = value }, "text");
            Put(Row(Small("Text"), text));
        }
        if (kind.HasSurface)
        {
            var surfaces = new OptionButton { FitToLongestItem = false, ThemeTypeVariation = DesignTheme.Small, ClipText = true, FocusMode = Control.FocusModeEnum.None, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            foreach (var surface in Enum.GetValues<RoadSurface>()) surfaces.AddItem(surface switch { RoadSurface.Path => "Light paving", _ => surface.ToString() });
            surfaces.Selected = (int)(thing().Surface ?? RoadSurface.Path);
            surfaces.ItemSelected += i => change(thing() with { Surface = (RoadSurface)(int)i }, "surface");
            Put(Row(Small("Surface"), surfaces));
        }
        if (kind.Colour is not null)
        {
            var colour = new ColorPickerButton { Color = new Color(kind.ColourOf(thing())), EditAlpha = false, FocusMode = Control.FocusModeEnum.None, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 28) };
            colour.ColorChanged += c => change(thing() with { Colour = "#" + c.ToHtml(false) }, "colour");
            Put(Row(Small("Colour"), colour));
        }
        if (kind.File is not null) Files(kind, thing, change);
        if (kind.Id != ObjectCatalog.Signal) return;
        var name_ = new LineEdit { Text = thing().Text ?? "", PlaceholderText = "for example N1", MaxLength = 20, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        name_.TextChanged += value => change(thing() with { Text = value.Length == 0 ? null : value }, "text");
        Put(Row(Small("Name"), name_));
        SignalFields(key => thing().Tags?.GetValueOrDefault(key), (tags, what) =>
        {
            var all = new SortedDictionary<string, string>(thing().Tags ?? []);
            foreach (var (key, value) in tags)
                if (value is null) all.Remove(key);
                else all[key] = value;
            change(thing() with { Tags = all }, what);
        });
    }

    /// <summary>What a signal is made of: one choice for each OpenStreetMap key that the rules know.</summary>
    private void SignalFields(Func<string, string?> get, Action<Dictionary<string, string?>, string> set)
    {
        foreach (var group in _editor.Rules.Types.Where(t => t.Value is { Key: not null, Title: not null }).GroupBy(t => t.Value.Key!))
        {
            var types = group.ToList();
            var choice = new OptionButton { FitToLongestItem = false, ThemeTypeVariation = DesignTheme.Small, FocusMode = Control.FocusModeEnum.None, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true };
            choice.AddItem("none");
            foreach (var type in types) choice.AddItem(type.Value.Title);
            var now = get(group.Key);
            choice.Selected = types.FindIndex(t => t.Key == now) + 1;
            if (now is not null && choice.Selected == 0)
            {
                // Something from the map that the rules do not know.
                choice.AddItem(now);
                choice.Selected = types.Count + 1;
            }
            choice.ItemSelected += i =>
            {
                if (i > types.Count) return;
                // What the map said about the old type does not fit any more.
                set(new() { [group.Key] = i == 0 ? null : types[(int)i - 1].Key, [group.Key + ":states"] = null }, group.Key);
                Refresh();
            };
            Put(Row(Small(group.Key switch { "main" => "Main", "combined" => "Combined", "distant" => "Distant", "minor" => "Shunting", "speed_limit" => "Speed", "speed_limit_distant" => "Announced", var other => other }), choice));
            if (!group.Key.StartsWith("speed_limit") || now is null) continue;
            Put(Number("shows", "km/h", double.TryParse(get(group.Key + ":speed")?.Split(';')[0], System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0, 0, 400,
                value => set(new() { [group.Key + ":speed"] = value > 0 ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) : null }, group.Key), 10));
        }
        var sides = new[] { ("On the right", (string?)null), ("On the left", "left"), ("On a gantry", "bridge") };
        var side = new OptionButton { FitToLongestItem = false, ThemeTypeVariation = DesignTheme.Small, ClipText = true, FocusMode = Control.FocusModeEnum.None, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (var (text, _) in sides) side.AddItem(text);
        side.Selected = get("position") switch { "left" => 1, "bridge" or "overhead" => 2, _ => 0 };
        side.ItemSelected += i => set(new() { ["position"] = sides[i].Item2 }, "position");
        Put(Row(Small("Stands"), side));
    }

    private void Files(ObjectKind kind, Func<PackObject> thing, Action<PackObject, string> change)
    {
        var files = _editor.Pack!.Info.Files.Keys.Where(f => kind.File!.Contains(System.IO.Path.GetExtension(f))).ToList();
        if (files.Count > 0)
        {
            var choice = new OptionButton { FitToLongestItem = false, ThemeTypeVariation = DesignTheme.Small, FocusMode = Control.FocusModeEnum.None, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true };
            foreach (var file in files) choice.AddItem(System.IO.Path.GetFileName(file));
            choice.Selected = thing().File is { } now ? files.IndexOf(now) : -1;
            choice.ItemSelected += i => change(thing() with { File = files[(int)i] }, "file");
            Put(Row(Small("File"), choice));
        }
        Put(Press("Take a file from the computer ...", () =>
        {
            var dialog = new FileDialog
            {
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = true,
                Title = kind.Name,
                Filters = [$"{string.Join(", ", kind.File!.Select(e => "*" + e))};{kind.Name}"],
            };
            AddChild(dialog);
            dialog.FileSelected += path =>
            {
                AskCredit(path, credit => Try(() =>
                {
                    var (file, _) = _editor.AddFile(path, credit);
                    change(thing() with { File = file }, "file");
                    Refresh();
                }));
                dialog.QueueFree();
            };
            dialog.Canceled += dialog.QueueFree;
            dialog.PopupCentered(new Vector2I(900, 600));
        }), Text(kind.Id == "model" ? "Binary glTF (.glb) with everything inside, 1 unit = 1 metre, up to 10 MB." : "PNG, JPEG or WebP, up to 4096 pixels wide and high."));
    }

    /// <summary>Nothing gets into a pack without saying where it is from.</summary>
    private void AskCredit(string path, Action<FileCredit> done)
    {
        var (author, source, license) = (new LineEdit { Text = string.Join(", ", _editor.Pack!.Info.Authors), PlaceholderText = "Name" }, new LineEdit { Text = "my own work", PlaceholderText = "Address of the page" }, Licenses());
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(460, 0) };
        foreach (var control in new Control[] { Text($"{System.IO.Path.GetFileName(path)}: only take what you made yourself or what has one of these licences. No real advertising, logos or recognisable people."),
            Small("Who made it"), author, Small("Where it is from"), source, Small("Licence"), license }) column.AddChild(control);
        var dialog = new ConfirmationDialog { Title = "Where is this from?" };
        dialog.AddChild(column);
        AddChild(dialog);
        dialog.Confirmed += () =>
        {
            if (author.Text.Trim().Length == 0 || source.Text.Trim().Length == 0) Say("Say who made it and where it is from.");
            else done(new(author.Text.Trim(), source.Text.Trim(), PackChecker.Licenses[license.Selected]));
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered();
    }

    private static OptionButton Licenses(string? now = null)
    {
        var choice = new OptionButton { FitToLongestItem = false, ThemeTypeVariation = DesignTheme.Small, ClipText = true, FocusMode = Control.FocusModeEnum.None };
        foreach (var name in LicenseNames) choice.AddItem(name);
        choice.Selected = Math.Max(0, PackChecker.Licenses.ToList().IndexOf(now ?? ""));
        return choice;
    }

    // ---- Selection

    private void ShowSelection()
    {
        if (_editor.Selected is { } thing)
        {
            var kind = ObjectCatalog.Find(thing.Kind);
            Put(Head(kind?.Name ?? thing.Kind));
            if (kind is not null)
            {
                Fields(() => _editor.Selected!, (next, what) => _editor.Replace(_editor.Selected!, next, what));
                if (kind.Shape == ObjectShape.Point && kind.Id != ObjectCatalog.Signal)
                    Put(Number("Turned by", "°", thing.Turn, 0, 360, value => _editor.Replace(_editor.Selected!, _editor.Selected! with { Turn = value }, "turn"), 1));
            }
            Put(Row(Press("Copy", _editor.Duplicate), Press("Delete", () => _editor.Replace(_editor.Selected!, null))));
            return;
        }
        switch (_editor.Found)
        {
            case Building building:
                Put(Head("Building from the map"), Text($"{building.Width:0.0} x {building.Depth:0.0} m, walls {building.Height:0.0} m"),
                    Press("Change it", () => _editor.Adopt(building)), Press("Remove it", _editor.RemoveFound));
                break;
            case PlatformPiece piece:
                Put(Head("Platform from the map"), Text($"{piece.Platform.Station} {piece.Platform.Tracks}"),
                    Press("Change it", () => _editor.Adopt(piece)), Press("Remove it", _editor.RemoveFound));
                break;
            case Signal signal:
                Put(Head($"Signal {signal.Data.Ref}".TrimEnd() + " from the map"));
                var correction = _editor.Pack!.Changes.Signals.GetValueOrDefault($"osm:node/{signal.Data.Id}") ?? new();
                string? Get(string key) => (correction.Tags ?? []).TryGetValue(key, out var own) ? own : signal.Data.Tags.GetValueOrDefault(key);
                SignalFields(Get, (tags, _) =>
                {
                    var all = new Dictionary<string, string?>(correction.Tags ?? []);
                    foreach (var (key, value) in tags) all[key] = value;
                    _editor.Correct(signal, correction = correction with { Tags = all });
                });
                Put(Press("Remove it", _editor.RemoveFound));
                break;
            case PackView view:
                Put(Head(view.Pack.Info.Name), Text($"This belongs to another pack, by {string.Join(", ", view.Pack.Info.Authors)}. To change it, start the editor again and choose that pack."));
                break;
            default:
                Put(Text("Click a building, a platform, a signal or something you have placed."));
                break;
        }
    }

    // ---- Brushes

    private void ShowBrush()
    {
        var shapes = new OptionButton { FitToLongestItem = false, ThemeTypeVariation = DesignTheme.Small, ClipText = true, FocusMode = Control.FocusModeEnum.None };
        foreach (var text in new[] { "Raise", "Lower", "Level to the height at the start", "Smooth", "Water", "What grows there" }) shapes.AddItem(text);
        shapes.Selected = (int)_editor.Shape;
        shapes.ItemSelected += i =>
        {
            _editor.Shape = (Editor.Brush)(int)i;
            Refresh();
        };
        Put(shapes, Number("Radius", "m", _editor.Radius, 2, 200, value => _editor.Radius = value, 1));
        if (_editor.Shape is Editor.Brush.Raise or Editor.Brush.Lower) Put(Number("Strength", "", _editor.Strength, 0.1, 5, value => _editor.Strength = value, 0.1));
        if (_editor.Shape == Editor.Brush.Cover)
        {
            var covers = Enum.GetValues<LandCover>().Where(c => c != LandCover.Unknown).ToList();
            var choice = new OptionButton { FitToLongestItem = false, ThemeTypeVariation = DesignTheme.Small, ClipText = true, FocusMode = Control.FocusModeEnum.None };
            foreach (var cover in covers) choice.AddItem(string.Concat(cover.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString())));
            choice.Selected = covers.IndexOf(_editor.Cover);
            choice.ItemSelected += i => _editor.Cover = covers[(int)i];
            Put(choice);
        }
        Put(Text($"The ground is stored every {_editor.Route.World.Layered.Terrain.Cell:0} m, so nothing smaller is possible. The track and its bank stay as they are."));
    }

    private void ShowClear()
    {
        var kinds = new (string Text, ClearKind? Kind)[]
        {
            ("Trees", ClearKind.Trees), ("Buildings from the map", ClearKind.Buildings), ("Roads from the map", ClearKind.Roads),
            ("Platforms from the map", ClearKind.Platforms), ("Retaining walls", ClearKind.Walls), ("Bring back the original", null),
        };
        var choice = new OptionButton { FitToLongestItem = false, ThemeTypeVariation = DesignTheme.Small, ClipText = true, FocusMode = Control.FocusModeEnum.None };
        foreach (var (text, _) in kinds) choice.AddItem(text);
        choice.Selected = Array.FindIndex(kinds, k => k.Kind == _editor.Clears);
        choice.ItemSelected += i => _editor.Clears = kinds[i].Kind;
        Put(choice, Number("Radius", "m", _editor.Radius, 2, 200, value => _editor.Radius = value, 1),
            Text("\"Bring back the original\" takes back what this pack has cleared or painted around a place."));
    }

    // ---- Sharing

    private void ShowSharing()
    {
        var info = _editor.Pack!.Info;
        void Set(Func<PackInfo, PackInfo> change) => _editor.Describe(change(_editor.Pack!.Info));
        var name = new LineEdit { Text = info.Name, MaxLength = 60 };
        name.TextChanged += value =>
        {
            Set(i => i with { Name = value });
            _name.Text = value;
        };
        var description = new TextEdit { Text = info.Description, PlaceholderText = "What have you built?", CustomMinimumSize = new Vector2(0, 90), WrapMode = TextEdit.LineWrappingMode.Boundary };
        description.TextChanged += () => Set(i => i with { Description = description.Text });
        var authors = new LineEdit { Text = string.Join(", ", info.Authors), PlaceholderText = "Your name or nickname" };
        authors.TextChanged += value =>
        {
            var names = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            Set(i => i with { Authors = names });
        };
        authors.FocusExited += () => _library.Packs.Settings = _library.Packs.Settings with { Authors = _editor.Pack!.Info.Authors };
        var license = Licenses(info.License);
        license.ItemSelected += i => Set(p => p with { License = PackChecker.Licenses[(int)i] });
        Put(Head("Share this pack"), Small("Name"), name, Small("Description"), description, Small("Made by"), authors, Small("Licence"), license,
            Text("Sending it opens a request on GitHub that everybody can see. After somebody has looked at it, everyone who drives here gets it automatically."),
            Press("Send to GitHub", Send, DesignTheme.Go), _job);
        if (_sent is { } address) Put(Press("Show the request on GitHub", () => OS.ShellOpen(address)));
        Put(new HSeparator(), Press("Open the folder of the pack", () => OS.ShellOpen(_editor.Pack!.Folder)),
            Text("Without an account on GitHub you can give this folder to somebody who has one."));
    }

    private void Send()
    {
        _editor.Save();
        var pack = _editor.Pack!;
        if (PackChecker.Check(pack.Folder) is { Count: > 0 } problems)
        {
            _job.Message = "Not yet:\n" + string.Join("\n", problems.Take(8));
            return;
        }
        var (store, addresses) = (_library.Packs, _library.Addresses);
        _sent = null;
        if (Job.Start(async (progress, cancel) =>
            {
                _token ??= await SignIn(addresses.GitHubClient, progress, cancel);
                try
                {
                    _sent = await new GitHubUploader(_token, addresses.PacksRepository).UploadAsync(pack, store.IsPublished(pack.Info.Id), progress, cancel);
                }
                catch (GitHubException e) when (e.Status == System.Net.HttpStatusCode.Unauthorized)
                {
                    _token = null;
                    throw;
                }
                store.MarkPublished(pack.Info.Id);
                return "Sent. Once it is accepted, everybody gets it.";
            }) is null) Say("Wait until the download in the background is ready.");
    }

    private static async Task<string> SignIn(string client, IProgress<BuildProgress> progress, CancellationToken cancel)
    {
        progress.Report(new("Signing in to GitHub", 0, 0));
        if (await GitHubLogin.FromToolAsync(cancel) is { } token) return token;
        var login = new GitHubLogin(client);
        if (!login.CanAsk)
            throw new GitHubException("Sending needs GitHub's command line tool: install \"gh\" from cli.github.com, run \"gh auth login\" once and try again.");
        var code = await login.AskAsync(cancel);
        progress.Report(new($"Type this code into the page that opens: {code.UserCode}", 0, 0));
        Callable.From(() =>
        {
            DisplayServer.ClipboardSet(code.UserCode);
            OS.ShellOpen(code.Page);
        }).CallDeferred();
        return await login.WaitAsync(code, cancel);
    }

    // ---- Small helpers

    private static Button Press(string text, Action pressed, string look = DesignTheme.Small)
    {
        // Without focus, so that no key presses a button by accident.
        var button = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, ClipText = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ThemeTypeVariation = look };
        button.Pressed += pressed;
        return button;
    }

    private static HBoxContainer Row(params Control[] controls)
    {
        var row = new HBoxContainer();
        foreach (var control in controls) row.AddChild(control);
        return row;
    }

    private static Label Small(string text) => new() { Text = text, CustomMinimumSize = new Vector2(100, 0) };

    private static Label Head(string text) => new() { Text = text, ClipText = true, ThemeTypeVariation = DesignTheme.Strong };

    private static Label Text(string text) => new() { Text = text, ThemeTypeVariation = DesignTheme.Note, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(100, 0) };

    private static HBoxContainer Number(string name, string unit, double value, double min, double max, Action<double> change, double step = 0.05)
    {
        var box = new SpinBox { MinValue = min, MaxValue = max, Step = step, CustomArrowStep = Math.Max(step, 0.1), Value = value, Format = unit.Length == 0 ? "" : $"%s {unit}", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.ValueChanged += v => change(Math.Round(v, 3));
        var label = Small(name);
        (label.CustomMinimumSize, label.AutowrapMode) = (new Vector2(130, 0), TextServer.AutowrapMode.WordSmart);
        return Row(label, box);
    }
}
