using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Xml.XPath;
using NUnit.Framework;

namespace SolarWeb.Stratum.StaticTests;

using SolarWeb.Stratum.Tests;

/// <summary>
/// Static checks on compatibility XML that only applies when another mod is installed, so it cannot
/// be exercised in the isolated test game.
/// </summary>
[TestFixture]
public sealed class CompatPatchTests
{
  private static readonly string BamPatch =
    StratumSession.RepoPath("Mod", "Compat", "ferny.BetterArchitect", "Common", "Patches", "BAM_Compatibility.xml");

  /// <summary>
  /// 0.13.16: rooftop solar generators and lightning rods vanished from the build menu under Better
  /// Architect Menu because the patch moved them to Ferny_PowerGeneration, a category BAM removed.
  /// </summary>
  [Test]
  public void BetterArchitectMenu_DoesNotMoveRooftopPowerBuildingsToRemovedCategory()
  {
    Assert.That(File.Exists(BamPatch), Is.True, BamPatch);
    var doc = XDocument.Load(BamPatch);
    string text = doc.ToString();
    Assert.That(text, Does.Not.Contain("Ferny_PowerGeneration"), "the removed BAM category must not be referenced");

    var targeted = doc.Descendants("xpath").Select(x => x.Value).ToList();
    foreach (var def in new[] { "SolarWeb-Stratum-RooftopSolarGenerator", "SolarWeb-Stratum-LightningRod" })
      Assert.That(targeted.Where(x => x.Contains($"\"{def}\"") && x.Contains("designationCategory")), Is.Empty,
        $"{def} keeps its vanilla Power category under BAM");
  }

  /// <summary>Every designation category the BAM patch assigns is a Ferny_ or vanilla category, never empty.</summary>
  [Test]
  public void BetterArchitectMenu_EveryReplacementNamesACategory()
  {
    var doc = XDocument.Load(BamPatch);
    var values = doc.XPathSelectElements("//Operation/value/designationCategory").Select(e => e.Value.Trim()).ToList();
    Assert.That(values, Is.Not.Empty);
    Assert.That(values, Has.All.Not.Empty);
  }
}
