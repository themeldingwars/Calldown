using System.Globalization;
using System.Text.RegularExpressions;

namespace Calldown.Launcher.Server;

/// <summary>
/// Turns the CollisionGenerator's log into a progress value. Zone and asset phases count their items, the navmesh bake
/// logs nothing until it's done, so that part advances with the time a bake usually takes.
/// </summary>
public sealed partial class CollisionProgress
{
    // Shares of a 12 minute run of zone 448 with assets: zone 23 s, assets 2 s, terrain 2:07, then two bakes of 5:31 and 4:13
    private const double ZoneShare = 0.03;
    private const double AssetShare = 0.01;
    private const double NavmeshGatherShare = 0.17;

    // One navmesh for small agents and one for large ones, each bake slows down towards its end if it takes longer
    private const int Bakes = 2;
    private static readonly TimeSpan TypicalBake = TimeSpan.FromMinutes(5);

    private Phase _phase = Phase.Checking;
    private int _total;
    private int _done;
    private DateTime _started;
    private DateTime _bakeStarted;
    private int _bakesDone;
    private bool _includeAssets;

    private enum Phase
    {
        Checking,
        Zone,
        Assets,
        NavmeshGather,
        NavmeshBake,
        Done,
    }

    public void Reset(bool includeAssets)
    {
        _phase = Phase.Checking;
        _total = 0;
        _done = 0;
        _bakesDone = 0;
        _started = DateTime.UtcNow;
        _includeAssets = includeAssets;
    }

    public void OnLine(ServerPart part, string line)
    {
        var message = Message().Match(line) is { Success: true } m ? m.Groups[1].Value : line;

        if (message.Contains("is current, nothing to do", StringComparison.Ordinal))
        {
            _phase = Phase.Done;
            Report(part, "Already built");
            return;
        }

        if (message.StartsWith("=== ZONE PHASE", StringComparison.Ordinal))
        {
            Enter(Phase.Zone);
        }
        else if (message.StartsWith("=== ASSET PHASE", StringComparison.Ordinal))
        {
            Enter(Phase.Assets);
        }
        else if (message.StartsWith("=== NAVMESH PHASE", StringComparison.Ordinal))
        {
            Enter(Phase.NavmeshGather);
        }
        else if (message.StartsWith("=== Summary", StringComparison.Ordinal) || message == "Done.")
        {
            _phase = Phase.Done;
        }
        else if (Count().Match(message) is { Success: true } count)
        {
            // "Zone 448: found 120 chunks to process", "Found 5678 asset files", "Zone 448: 120 chunks"
            _total = int.Parse(count.Groups[1].Value, CultureInfo.InvariantCulture);
            _done = 0;
        }
        else if (
            (_phase == Phase.Zone && message.Contains(": Processed ", StringComparison.Ordinal))
            || (_phase == Phase.Assets && message.Contains(": Loaded ", StringComparison.Ordinal))
            || (_phase == Phase.NavmeshGather && ChunkStatics().IsMatch(message))
        )
        {
            _done++;
        }
        else if (BakeStart().IsMatch(message))
        {
            _phase = Phase.NavmeshBake;
            _bakeStarted = DateTime.UtcNow;
        }
        else if (_phase == Phase.NavmeshBake && message.StartsWith("Built ", StringComparison.Ordinal))
        {
            _bakesDone = Math.Min(_bakesDone + 1, Bakes);
            _bakeStarted = DateTime.UtcNow;
        }
        else if (message.Contains("is current, nothing to bake", StringComparison.Ordinal))
        {
            _phase = Phase.Done;
        }

        Report(part, Describe());
    }

    // Called on a timer as well, the bake would look stuck otherwise
    public void Tick(ServerPart part)
    {
        if (_phase == Phase.NavmeshBake)
        {
            Report(part, Describe());
        }
    }

    private void Enter(Phase phase)
    {
        _phase = phase;
        _total = 0;
        _done = 0;
    }

    private double Value()
    {
        var assetShare = _includeAssets ? AssetShare : 0;
        var navmeshStart = ZoneShare + assetShare;
        var bakeShare = 1 - navmeshStart - NavmeshGatherShare;

        return _phase switch
        {
            Phase.Checking => 0,
            Phase.Zone => ZoneShare * Fraction(),
            Phase.Assets => ZoneShare + (assetShare * Fraction()),
            Phase.NavmeshGather => navmeshStart + (NavmeshGatherShare * Fraction()),
            Phase.NavmeshBake => navmeshStart + NavmeshGatherShare + (bakeShare * Math.Min(1, (_bakesDone + BakeFraction()) / Bakes)),
            _ => 1,
        };
    }

    private double Fraction() => _total > 0 ? Math.Clamp((double)_done / _total, 0, 1) : 0;

    // Linear up to 90 % of the typical time, then easing towards 95 %, so a slow PC never sees a full bar that keeps going
    private double BakeFraction()
    {
        if (_bakesDone >= Bakes)
        {
            return 0;
        }

        var t = (DateTime.UtcNow - _bakeStarted) / TypicalBake;
        return t < 0.9 ? t : 0.9 + (0.05 * (1 - Math.Exp(-(t - 0.9) * 2)));
    }

    private string Describe() =>
        _phase switch
        {
            Phase.Checking => "Checking the cache",
            Phase.Zone => _total > 0 ? $"Loading the zone, {_done:N0} of {_total:N0} chunks" : "Loading the zone",
            Phase.Assets => _total > 0 ? $"Loading the assets, {_done:N0} of {_total:N0}" : "Loading the assets",
            Phase.NavmeshGather => _total > 0 ? $"Collecting the terrain, {_done:N0} of {_total:N0} chunks" : "Collecting the terrain",
            Phase.NavmeshBake => $"Baking the navmesh, {Math.Min(_bakesDone + 1, Bakes)} of {Bakes}",
            _ => "Done",
        };

    private void Report(ServerPart part, string status)
    {
        var value = Value();
        var elapsed = DateTime.UtcNow - _started;
        var left = value > 0.05 && value < 1 ? TimeSpan.FromTicks((long)(elapsed.Ticks * (1 - value) / value)) : (TimeSpan?)null;

        var text = left is { } remaining
            ? $"{status} · {value:P0}, about {Minutes(remaining)} left"
            : value > 0 && value < 1 ? $"{status} · {value:P0}" : status;

        Ui.Run(() =>
        {
            part.Progress = value;
            part.Status = text;
        });
    }

    private static string Minutes(TimeSpan time) =>
        time.TotalMinutes < 1.5 ? "a minute" : $"{Math.Ceiling(time.TotalMinutes):0} minutes";

    // Serilog's console template of the generator: "[12:34:56 INF] message"
    [GeneratedRegex(@"^\[\d\d:\d\d:\d\d \w{3}\] (.*)$")]
    private static partial Regex Message();

    [GeneratedRegex(@"^(?:Zone \d+: (?:found )?|Found )(\d+) (?:chunks|asset files)")]
    private static partial Regex Count();

    [GeneratedRegex(@"^Baking \S+\.nav ")]
    private static partial Regex BakeStart();

    [GeneratedRegex(@"^Chunk .+: \d+ statics$")]
    private static partial Regex ChunkStatics();
}
