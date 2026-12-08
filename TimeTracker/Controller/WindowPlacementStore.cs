using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TimeTracker.Controller;

/// <summary>
///     A monitor as seen by the window, all values in physical pixels
/// </summary>
public sealed record ScreenInfo(int X, int Y, int Width, int Height, int WorkX, int WorkY, int WorkWidth, int WorkHeight, double Scaling, bool IsPrimary);

/// <summary>
///     Position (physical pixels) and size (device independent pixels) of the window in its normal state
/// </summary>
public sealed record WindowPlacement(int X, int Y, double Width, double Height, bool IsMaximized);

/// <summary>
///     Remembers the window placement for each monitor setup, so e.g. the docked laptop and the laptop alone keep their own
///     placement. A monitor setup is identified by the number of monitors and their position, resolution and scaling.
/// </summary>
public class WindowPlacementStore
{
    public const string FileName = "TimeTrackerWindow.json";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly Dictionary<string, WindowPlacement> _placements;

    public WindowPlacementStore(string file)
    {
        File = file;
        _placements = Read(file);
    }

    public string File { get; }

    /// <summary>
    ///     Identifies the monitor setup, independent of the order the monitors are reported in
    /// </summary>
    public static string CreateKey(IEnumerable<ScreenInfo> screens)
    {
        var parts = screens
            .OrderBy(_ => _.X).ThenBy(_ => _.Y)
            .Select(_ => string.Create(CultureInfo.InvariantCulture, $"{_.X},{_.Y},{_.Width}x{_.Height}@{_.Scaling:0.##}{(_.IsPrimary ? "*" : "")}"))
            .ToList();
        return $"{parts.Count}:{string.Join("|", parts)}";
    }

    /// <summary>
    ///     True if the title bar of the window is on the working area of a monitor, so the window can be moved
    /// </summary>
    public static bool IsVisible(WindowPlacement placement, IEnumerable<ScreenInfo> screens)
    {
        if (placement.Width <= 0 || placement.Height <= 0) return false;

        return screens.Any(screen =>
        {
            var x = placement.X + Math.Min(50, placement.Width * screen.Scaling / 2);
            var y = placement.Y + 10;
            return x >= screen.WorkX && x < screen.WorkX + screen.WorkWidth && y >= screen.WorkY && y < screen.WorkY + screen.WorkHeight;
        });
    }

    /// <summary>
    ///     The placement for the monitor setup if it is visible there, otherwise null
    /// </summary>
    public WindowPlacement? Get(IReadOnlyCollection<ScreenInfo> screens)
    {
        if (screens.Count == 0) return null;
        return _placements.TryGetValue(CreateKey(screens), out var placement) && IsVisible(placement, screens) ? placement : null;
    }

    public void Set(IReadOnlyCollection<ScreenInfo> screens, WindowPlacement placement)
    {
        if (screens.Count == 0) return;
        _placements[CreateKey(screens)] = placement;
    }

    public void Save()
    {
        var directory = Path.GetDirectoryName(File);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        System.IO.File.WriteAllText(File, JsonSerializer.Serialize(_placements, JsonOptions));
    }

    /// <summary>
    ///     The stored placements, none if the file is missing or invalid: a lost placement must not stop the start
    /// </summary>
    private static Dictionary<string, WindowPlacement> Read(string file)
    {
        try
        {
            if (!System.IO.File.Exists(file)) return [];
            return JsonSerializer.Deserialize<Dictionary<string, WindowPlacement>>(System.IO.File.ReadAllText(file)) ?? [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }
}
