using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Threading.Tasks;
using NUnit.Framework;
using SolarWeb.RimTestBridge.Client;

namespace SolarWeb.Stratum.Tests;

/// <summary>
/// One NUnit case per in-game [BridgeTest]. Names are read from the built TestBridge assembly's
/// metadata, so discovery works without a running game (the bridge names a test "Type.Method").
/// </summary>
[TestFixture]
public sealed class InGameTests
{
  public static IEnumerable<TestCaseData> Cases()
  {
    string dll = StratumSession.Metadata("StratumTestBridgeDll");
    if (!File.Exists(dll))
    {
      yield return new TestCaseData("(not built)").SetName("TestBridge assembly missing: " + dll);
      yield break;
    }
    foreach (var name in ReadBridgeTestNames(dll))
      yield return new TestCaseData(name).SetName(name);
  }

  [TestCaseSource(nameof(Cases))]
  public async Task Run(string name)
  {
    if (name == "(not built)") Assert.Fail("Build TestBridge/Stratum.TestBridge.csproj (Debug deploys it into the game).");
    var result = await InGameTestSource.RunAsync(name);
    if (result.Outcome == "Skipped") Assert.Ignore(result.Message ?? "skipped in game");
    if (result.Log is { Count: > 0 }) TestContext.WriteLine(string.Join("\n", result.Log));
  }

  private static IEnumerable<string> ReadBridgeTestNames(string path)
  {
    using var stream = File.OpenRead(path);
    using var pe = new PEReader(stream);
    var md = pe.GetMetadataReader();
    var names = new List<string>();
    foreach (var typeHandle in md.TypeDefinitions)
    {
      var type = md.GetTypeDefinition(typeHandle);
      string typeName = md.GetString(type.Name);
      foreach (var methodHandle in type.GetMethods())
      {
        var method = md.GetMethodDefinition(methodHandle);
        foreach (var caHandle in method.GetCustomAttributes())
        {
          if (AttributeName(md, md.GetCustomAttribute(caHandle)) == "BridgeTestAttribute")
            names.Add($"{typeName}.{md.GetString(method.Name)}");
        }
      }
    }
    return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
  }

  private static string? AttributeName(MetadataReader md, CustomAttribute ca)
  {
    if (ca.Constructor.Kind == HandleKind.MemberReference)
    {
      var parent = md.GetMemberReference((MemberReferenceHandle)ca.Constructor).Parent;
      if (parent.Kind == HandleKind.TypeReference) return md.GetString(md.GetTypeReference((TypeReferenceHandle)parent).Name);
    }
    else if (ca.Constructor.Kind == HandleKind.MethodDefinition)
    {
      var declaring = md.GetMethodDefinition((MethodDefinitionHandle)ca.Constructor).GetDeclaringType();
      return md.GetString(md.GetTypeDefinition(declaring).Name);
    }
    return null;
  }
}
