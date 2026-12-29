using System.Text.Json;
using RiverSentry.Contracts.Ingest;

namespace RiverSentry.TowerSimulator;

/// <summary>See docs/tower-ingest-api.md, "Simulator".</summary>
public static class Cli
{
    private sealed record KeyFile(List<KeyEntry> Towers);
    private sealed record KeyEntry(string Mac, string Key, string? Identity = null);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static async Task<int> Main(string[] args)
    {
        var command = args.FirstOrDefault() ?? "";
        string? Option(string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();

        if (command == "new-keys" && Option("--keys") is { } target)
            return NewKeys(target, int.TryParse(Option("--count"), out var n) ? n : 5);

        if (command is not ("demo" or "water" or "drill" or "clear" or "heartbeat")
            || Option("--url") is not { } url || Option("--keys") is not { } file)
        {
            Console.WriteLine("""
                new-keys --keys <file> [--count 5]     make keys for the simulated towers and print the setting value
                demo|water|drill|clear|heartbeat --url <api> --keys <file> [--minutes n]
                """);
            return 2;
        }

        var api = new Uri(url.TrimEnd('/') + "/");
        if (!api.IsLoopback && !api.Host.Contains("-dev.", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("The simulator only drives a local or development API.");
            return 2;
        }

        var keys = JsonSerializer.Deserialize<KeyFile>(await File.ReadAllTextAsync(file), Json)!.Towers;
        using var http = new HttpClient { BaseAddress = api, Timeout = TimeSpan.FromSeconds(60) };

        // A chain with internet at both ends, so two gateways. A fresh log number each run.
        var log = (uint)Random.Shared.Next(1, int.MaxValue);
        var chain = new SimulatedChain(
            keys.Select((k, i) => new SimTower(k.Mac, k.Key, i == 0 || i == keys.Count - 1, log + (uint)i)
            {
                Identity = k.Identity is { } hex ? new SimulatorKey(Convert.FromHexString(hex)) : null
            }).ToList(),
            http) { Loss = 0.2, Repeat = 0.2 };

        var last = chain.Towers.Count - 1;
        switch (command)
        {
            case "demo":
                await Step("Every tower reports");
                chain.Fault(Math.Min(2, last), 12);
                chain.Disarm(Math.Min(3, last));
                await Step("One tower has a radio fault, one is disarmed");
                chain.Phone(Math.Min(1, last), TowerAlarmKind.Drill, true, DemoPhone(1));
                await Step("A drill started from a phone");
                chain.Clear();
                await Step("Drill cleared");
                chain.Water(last);
                await Step("Water at the far end of the chain (left active)");
                break;
            case "water":
                chain.Water(last);
                await Step("Water alarm");
                break;
            case "drill":
                chain.Phone(0, TowerAlarmKind.Drill, true, DemoPhone(1));
                await Step("Drill");
                break;
            case "clear":
                await Step("Every tower reports armed: alarms from earlier runs end");
                break;
            default:
                await Step("Heartbeat");
                break;
        }

        if (int.TryParse(Option("--minutes"), out var minutes))
        {
            var until = DateTime.UtcNow.AddMinutes(minutes);
            while (DateTime.UtcNow < until)
            {
                await Task.Delay(TimeSpan.FromMinutes(5));
                await Step("Heartbeat");
            }
        }
        return 0;

        async Task Step(string what)
        {
            Console.WriteLine($"== {what}");
            // Lost records are asked for again: a few rounds bring everything up.
            for (var round = 0; round < 6; round++)
            {
                await chain.UploadAsync();
                if (chain.Towers.All(t => t.SavedUpTo >= t.Newest)) break;
            }
            foreach (var line in chain.Lines) Console.WriteLine("  " + line);
            chain.Lines.Clear();
        }
    }

    public static TowerPhoneRecord DemoPhone(ushort session) => new()
    {
        Session = session, Role = 2, BondId = 7, InstallId = "simulated-install", Manufacturer = "Simulated",
        Model = "Test phone", Os = "iOS 26 (simulated)", AppVersion = "0.0-sim", Person = "Simulated person",
        PhoneTimeSeconds = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()
    };

    private static int NewKeys(string file, int count)
    {
        var towers = new List<KeyEntry>();
        var hashes = new List<string>();
        for (var n = 1; n <= count; n++)
        {
            // The same fixed ids and MAC addresses as the API's simulated towers.
            var keyId = Guid.Parse($"51000000-0000-4000-8000-0000000002{n:D2}");
            var (text, hash) = TowerKeyText.Create(keyId);
            var identity = SimulatorKey.Create();
            towers.Add(new KeyEntry($"0251510000{n:D2}", text, Convert.ToHexString(identity.PrivateKey)));
            hashes.Add($"{hash}:{Convert.ToHexString(identity.PublicKey)}");
        }
        File.WriteAllText(file, JsonSerializer.Serialize(new KeyFile(towers), Json));
        Console.WriteLine($"Keys written to {file}. Keep them out of the repository.");
        Console.WriteLine($"API setting Simulation__KeyHashes={string.Join(",", hashes)}");
        return 0;
    }
}
