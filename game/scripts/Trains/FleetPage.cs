using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Units;
using Weltgleis.Core.Vehicles;
using Weltgleis.Game.Style;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game.Trains;

/// <summary>The vehicles on this computer, and everything about the chosen one.</summary>
/// <param name="more">Leads to the downloads.</param>
/// <param name="drive">Called with the vehicle that is to be driven.</param>
public partial class FleetPage(Library library, Action back, Action more, Action<Carriage> drive) : Page(library, "My Fleet", back, PageLayout.Free)
{
    private const float CardScale = 8, LargeScale = 18; // pixels per metre

    private static readonly (string Name, VehicleKind? Kind)[] Kinds =
        [("All", null), ("Locomotives", VehicleKind.Locomotive), ("Coaches", VehicleKind.Coach), ("Wagons", VehicleKind.Wagon)];

    private readonly HFlowContainer _grid = VehicleCard.Grid();
    private VBoxContainer _about = null!;
    private VehicleKind? _kind;
    private Carriage? _chosen;
    private Button? _delete;

    protected override void Fill()
    {
        Corner.AddChild(Button(Glyph.Plus, "Get more trains", more));
        var column = AddBox();
        column.AddChild(Segments(Kinds.Select(k => k.Name).ToArray(), 0, i =>
        {
            _kind = Kinds[i].Kind;
            ShowFleet();
        }));
        AddList(column).AddChild(_grid);
        _about = AddBox(620, 32);
        _about.AddThemeConstantOverride("separation", 6);
    }

    public override void Open()
    {
        ShowFleet();
        TakePictures(ShowFleet);
    }

    public override void _Process(double delta)
    {
        if (_delete is not null) _delete.Disabled = Job.IsBusy;
    }

    private static bool Same(Carriage a, Carriage b) => a.Vehicle.Info.Id == b.Vehicle.Info.Id && a.Livery.Info.Id == b.Livery.Info.Id;

    private void ShowFleet()
    {
        var all = Library.Stock().SelectMany(v => v.Liveries.Select(l => new Carriage(v, l))).Where(c => _kind is null || c.Vehicle.Info.Kind == _kind).ToList();
        _chosen = all.FirstOrDefault(c => _chosen is not null && Same(c, _chosen)) ?? all.FirstOrDefault();
        Clear(_grid);
        foreach (var carriage in all)
        {
            var card = new VehicleCard(Library.Pictures, carriage, CardScale, Choose, drag: false) { Chosen = _chosen == carriage };
            _grid.AddChild(card);
        }
        if (all.Count == 0) _grid.AddChild(new Label { Text = "Nothing of this kind on this computer yet." });
        About();
    }

    private void Choose(Carriage carriage)
    {
        _chosen = carriage;
        foreach (var card in _grid.GetChildren().OfType<VehicleCard>()) card.Chosen = card.Carriage == carriage;
        About();
    }

    private void About()
    {
        Clear(_about);
        _delete = null;
        if (_chosen is not { } chosen) return;
        var name = Text(chosen.Vehicle.Info.Name);
        name.ThemeTypeVariation = DesignTheme.Heading;
        _about.AddChild(name);
        _about.AddChild(Text(chosen.Livery.Info.Name + (chosen.Vehicle.Own ? " (yours)" : "")));
        var picture = new CenterContainer { CustomMinimumSize = new Vector2(0, 130) };
        var length = (float)chosen.Definition.Length;
        picture.AddChild(new VehiclePicture(Library.Pictures.Of(chosen), Math.Min(LargeScale, 530 / length)));
        _about.AddChild(picture);
        if (chosen.Vehicle.Info.Description.Length > 0) _about.AddChild(Text(chosen.Vehicle.Info.Description));

        // Facts of this one vehicle, as if it were a train.
        var alone = new Consist([chosen.Coupled]);
        foreach (var (what, value) in new[]
                 {
                     ("Length", $"{alone.Length:0.0} m"),
                     ("Weight", $"{alone.Mass / 1000:0} t"),
                     ("Power", alone.Power > 0 ? $"{alone.Power / 1e6:0.0} MW" : ""),
                     ("Top speed", alone.MaxSpeed is { } speed ? $"{SpeedConversion.ToKilometresPerHour(speed):0} km/h" : ""),
                 })
        {
            if (value.Length == 0) continue;
            var rule = new HSeparator();
            rule.AddThemeConstantOverride("separation", 4);
            _about.AddChild(rule);
            var row = new HBoxContainer();
            row.AddChild(new Label { Text = what, SizeFlagsHorizontal = SizeFlags.ExpandFill });
            var figure = new Label { Text = value, ThemeTypeVariation = DesignTheme.Heading };
            figure.AddThemeFontOverride("font", Design.CondensedBold);
            row.AddChild(figure);
            _about.AddChild(row);
        }

        _about.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        var go = Button(Glyph.Play, "Drive this one", () => drive(chosen), DesignTheme.Primary);
        go.CustomMinimumSize = new Vector2(0, 80);
        _about.AddChild(go);
        // Only what was downloaded can be thrown away; own vehicles are the player's files.
        if (chosen.Vehicle.Own || !Library.Trains.Has(chosen.Vehicle.Info.Id, chosen.Livery.Info.Id)) return;
        var delete = DeleteButton("Delete", () =>
        {
            Library.Trains.Remove(chosen.Vehicle.Info.Id, chosen.Livery.Info.Id);
            _chosen = null;
            ShowFleet();
        });
        delete.CustomMinimumSize = new Vector2(0, 70);
        _about.AddChild(_delete = delete);
    }
}
