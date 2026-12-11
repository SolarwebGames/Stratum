using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using SolarWeb.RimTestBridge.Client;

namespace SolarWeb.Stratum.Tests;

/// <summary>
/// One RimWorld for the whole run: an isolated profile with only Core, the DLCs and Stratum, so the
/// results never depend on the user's mod list (Kalyphos, for one, hooks the vacuum checks these
/// tests drive).
/// </summary>
[SetUpFixture]
public sealed class StratumSession
{
  /// <summary>
  /// STRATUM_TEST_MODS picks extra mods, comma-separated: "sos2" adds Vehicle Framework and Save Our
  /// Ship 2. Tests for a missing mod report Skipped.
  /// </summary>
  public static readonly string[] Mods = BuildModList(Environment.GetEnvironmentVariable("STRATUM_TEST_MODS"));

  private static string[] BuildModList(string? extras)
  {
    var mods = new System.Collections.Generic.List<string>
    {
      "brrainz.harmony",
      "solarweb.rimtestbridge",
      "ludeon.rimworld",
      "ludeon.rimworld.royalty",
      "ludeon.rimworld.ideology",
      "ludeon.rimworld.biotech",
      "ludeon.rimworld.odyssey",
    };
    foreach (var extra in (extras ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
      switch (extra.ToLowerInvariant())
      {
        case "sos2":
          mods.Add("smashphil.vehicleframework");
          mods.Add("kentington.saveourship2");
          break;
        default:
          throw new ArgumentException($"Unknown STRATUM_TEST_MODS entry '{extra}' (known: sos2).");
      }
    }
    mods.Add("solarweb.stratum"); // after the mods it has compatibility for
    mods.Add("solarweb.stratum.testbridge"); // the dev-only mod carrying the in-game tests
    return mods.ToArray();
  }

  public static RimWorldProcessHarness Harness { get; private set; } = default!;
  public static RimBridgeClient Client => Harness.Client;

  private static bool Attach => Environment.GetEnvironmentVariable("RIMBRIDGE_STRATUM_ATTACH") == "1";

  [OneTimeSetUp]
  public async Task StartGame()
  {
    var options = new HarnessOptions
    {
      QuickTest = true,
      StartupTimeout = TimeSpan.FromMinutes(4),
    };
    if (Attach)
    {
      options.Port = InGameTestSource.Port;
    }
    else
    {
      options.IsolatedProfile = true;
      options.Port = int.TryParse(Environment.GetEnvironmentVariable("RIMBRIDGE_STRATUM_PORT"), out int fixedPort)
        ? fixedPort
        : RimWorldProcessHarness.FreePort();
      foreach (var m in Mods) options.Mods.Add(m);
    }

    TestContext.Progress.WriteLine(Attach
      ? $"Attaching to RimWorld on port {options.Port}"
      : $"Launching isolated RimWorld on port {options.Port} with {string.Join(", ", Mods)}");
    Harness = await RimWorldProcessHarness.ConnectOrLaunchAsync(options);
    InGameTestSource.Port = Harness.Port;
    await Client.WaitUntilPlayingAsync(TimeSpan.FromMinutes(4));
    await Client.SetIsolationAsync(storyteller: false, raids: false, disease: false, weather: false, wildlife: false);

    var listed = await Client.InvokeAsync("tests.list", new { category = "Stratum" });
    int count = listed.GetProperty("tests").GetArrayLength();
    if (count == 0)
      Assert.Fail("The game has no Stratum in-game tests. Build TestBridge/Stratum.TestBridge.csproj in Debug (it deploys the dev mod " +
                  "to Mods/StratumTestBridge) and make sure RimTestBridge, Stratum and SolarWeb.Stratum.TestBridge are active.");
    TestContext.Progress.WriteLine($"{count} Stratum in-game tests registered.");

    await ReportLoadErrorsAsync();
  }

  /// <summary>Stratum's own load-time errors fail the run; other mods' are only reported.</summary>
  private static async Task ReportLoadErrorsAsync()
  {
    var logs = await Client.InvokeAsync("logs.get", new { afterSeq = 0, level = "Error", limit = 200 });
    var errors = logs.GetProperty("entries").EnumerateArray()
      .Select(e => (e.GetProperty("message").GetString() ?? "").Split('\n')[0])
      .Distinct().ToList();
    if (errors.Count == 0) return;
    TestContext.Progress.WriteLine($"!!! {errors.Count} distinct error(s) logged while loading:\n  " + string.Join("\n  ", errors.Take(30)));
    var stratum = errors.Where(e => e.Contains("Stratum", StringComparison.OrdinalIgnoreCase)).ToList();
    if (stratum.Count > 0 && Harness.Process != null)
      Assert.Fail("Stratum logged errors while loading:\n  " + string.Join("\n  ", stratum));
  }

  [OneTimeTearDown]
  public async Task StopGame()
  {
    if (Harness != null) await Harness.DisposeAsync();
  }

  public static string Metadata(string key) =>
    typeof(StratumSession).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value
    ?? throw new InvalidOperationException($"Assembly metadata {key} missing.");

  public static string RepoPath(params string[] parts) => Path.Combine([Metadata("StratumRepoRoot"), .. parts]);
}
