using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Weltgleis.Core.Units;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game.Trains;

/// <summary>The downloads of vehicles: what there is on GitHub, livery by livery, and what is on this computer.</summary>
public partial class VehiclesPage(Library library, Action back, bool fleet, Action other, Action<Carriage> drive)
    : Page(library, fleet ? "My Fleet" : "Train Downloads", back, PageLayout.Wide)
{
    private const float PictureScale = 7.5f; // pixels per metre

    private readonly JobBar _job = new();
    private readonly LineEdit _search = new() { PlaceholderText = "Find a vehicle or livery", ClearButtonEnabled = true };
    private VBoxContainer _list = null!;
    private Button _all = null!;

    protected override void Fill()
    {
        Column.AddChild(Text("Locomotives, coaches and wagons for your trains. Choose the liveries that you want to have. Updates come by themselves."));
        Column.AddChild(_job);
        Column.AddChild(_search);
        _search.TextChanged += _ => Refresh();
        _list = AddList();
        Column.AddChild(new HSeparator());
        var end = new HBoxContainer();
        end.AddChild(Button(fleet ? "Get more trains" : "My Fleet", other));
        end.AddChild(Button("Look for new ones", Look));
        end.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        end.AddChild(_all = Button("", () => Download(Missing())));
        Column.AddChild(end);
        _job.Finished += _ => Refresh();
    }

    public override void Open()
    {
        Refresh();
        if (!Job.IsBusy) Look();
    }

    private void Look() => Job.Start(async (progress, cancel) =>
    {
        progress.Report(new("Looking for vehicles", 0, 0));
        using var downloader = new TrainDownloader(Library.Trains, Library.Addresses);
        if (!await downloader.RefreshAsync(cancel)) return "No connection to the list of vehicles. This is what was there last time.";
        await downloader.FetchPicturesAsync(cancel);
        var outdated = downloader.Outdated();
        await downloader.DownloadAsync(outdated, progress, cancel);
        return outdated.Count == 0 ? "" : $"Brought up to date: {string.Join(", ", outdated.Select(p => p.Vehicle.Name).Distinct())}.";
    });

    private void Download(IReadOnlyList<(VehicleEntry Vehicle, LiveryEntry Livery)> wanted)
    {
        var job = Job.Start(async (progress, cancel) =>
        {
            using var downloader = new TrainDownloader(Library.Trains, Library.Addresses);
            await downloader.DownloadAsync(wanted, progress, cancel);
            return wanted.Count == 1 ? $"{wanted[0].Vehicle.Name}, {wanted[0].Livery.Name} is ready." : $"{wanted.Count} liveries are ready.";
        });
        if (job is null) _job.Message = "Something else is being downloaded. Please wait until it is done.";
        Refresh();
    }

    private IReadOnlyList<(VehicleEntry Vehicle, LiveryEntry Livery)> Missing() => Library.Trains.Index.Vehicles.Where(v => v.IsKnownFormat)
        .SelectMany(v => v.Liveries.Where(l => !Library.Trains.Has(v.Id, l.Id)).Select(l => (v, l))).ToList();

    private void Refresh()
    {
        Clear(_list);
        var busy = Job.IsBusy;
        bool Wanted(string text) => text.Contains(_search.Text, StringComparison.CurrentCultureIgnoreCase);
        foreach (var vehicle in Library.Trains.Index.Vehicles.OrderBy(v => v.Kind).ThenBy(v => v.Name, StringComparer.CurrentCulture))
        {
            var liveries = vehicle.Liveries.Where(l => Wanted($"{vehicle.Name} {l.Name}")).ToList();
            if (liveries.Count > 0) _list.AddChild(Entry(vehicle, liveries, busy));
        }
        if (_list.GetChildCount() == 0) _list.AddChild(Text(_search.Text.Length > 0 ? "Nothing with this name." : "Nothing here yet."));

        var missing = Missing();
        _all.Visible = missing.Count > 1;
        _all.Disabled = busy;
        _all.Text = $"Download all {missing.Count}, {Bytes(missing.Select(m => m.Vehicle).Distinct().Sum(v => v.Size) + missing.Sum(m => m.Livery.Size))}";
    }

    private PanelContainer Entry(VehicleEntry vehicle, List<LiveryEntry> liveries, bool busy)
    {
        var panel = new PanelContainer();
        var style = new StyleBoxFlat { BgColor = new Color(0.16f, 0.17f, 0.2f), ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 8, ContentMarginBottom = 10 };
        style.SetCornerRadiusAll(4);
        panel.AddThemeStyleboxOverride("panel", style);
        var column = new VBoxContainer();
        panel.AddChild(column);
        var name = new Label { Text = vehicle.Name };
        name.AddThemeFontSizeOverride("font_size", 19);
        column.AddChild(name);
        column.AddChild(Text(string.Join(", ", new[]
        {
            vehicle.Description, $"{vehicle.Shape.Length:0.0} m", vehicle.Power is { } power ? $"{power / 1e6:0.0} MW" : "",
            vehicle.MaxSpeed is { } speed ? $"up to {SpeedConversion.ToKilometresPerHour(speed):0} km/h" : "",
        }.Where(t => t.Length > 0))));
        if (!vehicle.IsKnownFormat)
        {
            column.AddChild(Text("Needs a newer version of the game."));
            return panel;
        }
        foreach (var livery in liveries)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 16);
            // As wide as the longest, so that the names stand below each other.
            var picture = new CenterContainer { CustomMinimumSize = new Vector2(27 * PictureScale, 0) };
            picture.AddChild(new VehiclePicture(Library.Pictures.Of(Library.Trains, vehicle, livery), PictureScale));
            row.AddChild(picture);
            var there = Library.Trains.Has(vehicle.Id, livery.Id);
            var text = Text($"{livery.Name}\nby {string.Join(", ", livery.Authors)}, {(there ? "on this computer" : Bytes(livery.Size + (Library.Trains.Has(vehicle.Id) ? 0 : vehicle.Size)))}");
            (text.SizeFlagsHorizontal, text.TooltipText, text.MouseFilter) = (SizeFlags.ExpandFill, livery.License, MouseFilterEnum.Pass);
            row.AddChild(text);
            var button = there
                ? DeleteButton("Delete", () =>
                {
                    Library.Trains.Remove(vehicle.Id, livery.Id);
                    Refresh();
                })
                : Button("Download", () => Download([(vehicle, livery)]));
            (button.Disabled, button.SizeFlagsVertical, button.CustomMinimumSize) = (busy, SizeFlags.ShrinkCenter, new Vector2(110, 0));
            row.AddChild(button);
            column.AddChild(row);
        }
        return panel;
    }

    private static string Bytes(long bytes) => bytes < 100_000 ? $"{Math.Max(1, bytes / 1000)} kB" : $"{bytes / 1e6:0.0} MB";
}
