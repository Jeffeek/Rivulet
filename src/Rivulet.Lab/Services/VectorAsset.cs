using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Media;
using Avalonia.Platform;

namespace Rivulet.Lab.Services;

public sealed record VectorGeometry(Geometry Geometry, Color Fill, double Width, double Height);

/// <summary>Loads linked SVG package vectors and converts their path data to Avalonia geometry.</summary>
public static partial class VectorAsset
{
    private static readonly ConcurrentDictionary<string, VectorGeometry> Cache = new();

    [GeneratedRegex("viewBox=\"\\s*([-\\d.]+)[ ,]+([-\\d.]+)[ ,]+([-\\d.]+)[ ,]+([-\\d.]+)\\s*\"")]
    private static partial Regex ViewBoxRegex();

    [GeneratedRegex("<path[^>]*\\sd=\"([^\"]+)\"[^>]*>")]
    private static partial Regex PathRegex();

    [GeneratedRegex("fill=\"(#[0-9a-fA-F]{6})\"")]
    private static partial Regex FillRegex();

    public static VectorGeometry Load(string key)
    {
        return Cache.GetOrAdd(key, static k =>
        {
            var file = k switch
            {
                "OpenTelemetry" => "Rivulet.Diagnostics.OpenTelemetry",
                "SqlServer" => "Rivulet.Sql.SqlServer",
                "PostgreSql" => "Rivulet.Sql.PostgreSql",
                "MySql" => "Rivulet.Sql.MySql",
                "Pipeline" => "Rivulet.Pipeline",
                _ => "Rivulet." + k
            };
            var uri = new Uri($"avares://Rivulet.Lab/Assets/PackageVectors/{file}.svg");
            using var stream = AssetLoader.Open(uri);
            using var reader = new StreamReader(stream);
            var svg = reader.ReadToEnd();

            var vb = ViewBoxRegex().Match(svg);
            var w = vb.Success ? double.Parse(vb.Groups[3].Value, CultureInfo.InvariantCulture) : 1000;
            var h = vb.Success ? double.Parse(vb.Groups[4].Value, CultureInfo.InvariantCulture) : 1000;

            var path = PathRegex().Match(svg);
            var fill = FillRegex().Match(svg);
            var color = fill.Success ? Color.Parse(fill.Groups[1].Value) : Color.Parse("#0FA4CA");
            var geometry = path.Success ? ParseGeometry(path.Groups[1].Value) : new StreamGeometry();
            return new VectorGeometry(geometry, color, w, h);
        });
    }

    [GeneratedRegex("[MmCcSsQqTtLlHhVvAaZz]")]
    private static partial Regex CommandRegex();

    [GeneratedRegex("-?\\d*\\.?\\d+(?:[eE][+-]?\\d+)?")]
    private static partial Regex NumberRegex();

    /// <summary>
    ///     Some exported SVGs (e.g. Rivulet.Hosting.svg) end mid-curve. Drop trailing incomplete commands,
    ///     matching how browsers tolerate them, instead of failing the whole mark.
    /// </summary>
    private static Geometry ParseGeometry(string d)
    {
        var current = d;
        for (var attempt = 0; attempt < 24; attempt++)
        {
            try
            {
                return Geometry.Parse(current);
            }
            catch
            {
                var next = TrimIncompleteTail(current);
                if (next.Length == current.Length) break;
                current = next;
            }
        }
        return new StreamGeometry();
    }

    private static string TrimIncompleteTail(string d)
    {
        var commands = CommandRegex().Matches(d);
        if (commands.Count == 0) return d;
        var last = commands[^1];
        var per = last.Value switch
        {
            "C" or "c" => 6,
            "S" or "s" or "Q" or "q" => 4,
            "A" or "a" => 7,
            "H" or "h" or "V" or "v" => 1,
            "M" or "m" or "L" or "l" or "T" or "t" => 2,
            _ => 0
        };
        if (per == 0) return d[..last.Index];

        var tail = d[(last.Index + 1)..];
        var numbers = NumberRegex().Matches(tail);
        var complete = numbers.Count / per;
        if (complete == 0) return d[..last.Index].TrimEnd();
        var lastKept = numbers[complete * per - 1];
        var end = lastKept.Index + lastKept.Length;
        return d[..(last.Index + 1 + end)];
    }
}
