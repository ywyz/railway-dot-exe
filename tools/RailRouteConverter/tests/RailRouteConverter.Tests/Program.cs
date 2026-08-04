using System.Text.Json;
using MessagePack;
using MessagePack.Resolvers;
using RailRouteConverter;

var tests = new (string Name, Action Run)[]
{
    ("legacy metadata, topology and timetable", LegacyMap),
    ("legacy JSON metadata header", LegacyJsonMetadata),
    ("MessagePack-CSharp Lz4BlockArray", SavedMapLz4),
    ("SavedGame 2.3 modelObjectData", SavedGame23ModelData),
    ("invalid saved map rejected", InvalidSavedMap),
    ("file size boundary", FileSizeBoundary),
    ("deterministic RailOS dev draft", DeterministicDev),
    ("RailOS dev validator cross-checks inactive platforms", DevValidatorPlatformCrossCheck),
    ("explicit-profile RailOS timetable draft", TimetableDraft),
    ("local-use-only provenance report", ProvenanceReport),
    ("redistribution requires evidence", RedistributionRequiresEvidence)
};
var failures = 0;
foreach (var test in tests)
{
    try { test.Run(); Console.WriteLine($"PASS {test.Name}"); }
    catch (Exception ex) { failures++; Console.Error.WriteLine($"FAIL {test.Name}: {ex}"); }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} tests passed.");
return failures == 0 ? 0 : 1;

static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

static void LegacyMap()
{
    var result = new MapInputReader().Read(Fixture("legacy-level.txt"));
    Equal(RailRouteInputKind.LegacyLevelText, result.Source.InputKind);
    Equal("Synthetic Junction", result.Source.MapName);
    Equal("11111111-2222-3333-4444-555555555555", result.Source.MapUuid);
    True(result.Topology.Nodes.Count >= 7, "Expected synthetic track nodes.");
    Equal(1, result.Topology.Services.Count);
    Equal(LicenseStatus.LocalUseOnly, result.Source.LicenseStatus);
    Equal(64, result.Source.Sha256.Length);
}

static void LegacyJsonMetadata() => WithTemporaryDirectory(directory =>
{
    var input = Path.Combine(directory, "level.txt");
    File.WriteAllText(input, "{\"GameVersion\":\"1.1.20\",\"Name\":\"Synthetic JSON Header\",\"Uuid\":\"11111111-2222-3333-4444-555555555555\"}\n~--_a1_--~\n+++stations\na=Synthetic|x\n+++timetable\n");
    var result = new MapInputReader().Read(input);
    Equal("Synthetic JSON Header", result.Source.MapName);
    Equal("11111111-2222-3333-4444-555555555555", result.Source.MapUuid);
});

static void SavedMapLz4()
{
    var json = JsonDocument.Parse(File.ReadAllText(Fixture("saved-map-source.json")));
    var payload = JsonToObject(json.RootElement);
    var options = MessagePackSerializerOptions.Standard
        .WithResolver(ContractlessStandardResolver.Instance)
        .WithCompression(MessagePackCompression.Lz4BlockArray);
    WithTemporaryDirectory(directory =>
    {
        var workshopDirectory = Path.Combine(directory, "1234567890");
        Directory.CreateDirectory(workshopDirectory);
        var input = Path.Combine(workshopDirectory, "savedMap.bytes");
        File.WriteAllBytes(input, MessagePackSerializer.Serialize(payload, options));
        var result = new MapInputReader().Read(input);
        Equal(RailRouteInputKind.SavedMapMessagePack, result.Source.InputKind);
        Equal("1234567890", result.Source.WorkshopId);
        Equal("Synthetic LZ4 Junction", result.Source.MapName);
        Equal(2, result.Topology.Nodes.Count);
    });
}

static void InvalidSavedMap() => WithTemporaryDirectory(directory =>
{
    var input = Path.Combine(directory, "savedMap.bytes");
    File.WriteAllBytes(input, [0xC1]);
    Throws<MapReadException>(() => new MapInputReader().Read(input));
});

static void SavedGame23ModelData() => WithTemporaryDirectory(directory =>
{
    var payload = new Dictionary<string, object?>
    {
        ["gameVersion"] = "2.3.24",
        ["savedNodeRepository"] = new Dictionary<string, object?>
        {
            ["nodes"] = new object?[]
            {
                new Dictionary<string, object?>
                {
                    ["Name"] = "node:Track:synthetic",
                    ["RailNetworkData"] = null,
                    ["modelObjectData"] = new object?[]
                    {
                        0,
                        new Dictionary<string, object?>
                        {
                            ["bendingGridPoints"] = new object?[]
                            {
                                new object?[] { 0, 0 }, new object?[] { 3, 0 }
                            }
                        }
                    }
                }
            }
        }
    };
    var options = MessagePackSerializerOptions.Standard
        .WithResolver(ContractlessStandardResolver.Instance)
        .WithCompression(MessagePackCompression.Lz4BlockArray);
    var input = Path.Combine(directory, "savedMap.bytes");
    File.WriteAllBytes(input, MessagePackSerializer.Serialize(payload, options));
    var result = new MapInputReader().Read(input);
    Equal("2.3.24", result.Source.GameVersion);
    True(result.Topology.Nodes.Count >= 4, "2.3 modelObjectData track was not mapped.");
});

static void FileSizeBoundary() => WithTemporaryDirectory(directory =>
{
    var input = Path.Combine(directory, "savedMap.bytes");
    File.WriteAllBytes(input, new byte[9]);
    Throws<MapReadException>(() => new MapInputReader().Read(input, new() { Limits = new(MaxFileBytes: 8) }));
});

static void DeterministicDev()
{
    var document = new MapInputReader().Read(Fixture("legacy-level.txt"));
    WithTemporaryDirectory(directory =>
    {
        var first = Path.Combine(directory, "first.dev");
        var second = Path.Combine(directory, "second.dev");
        var exporter = new RailOsDevExporter();
        exporter.Export(document, first);
        exporter.Export(document, second);
        True(File.ReadAllBytes(first).SequenceEqual(File.ReadAllBytes(second)), "DEV output differs for identical input.");
        var contents = File.ReadAllText(first);
        True(contents.Contains("**Active elements**\0", StringComparison.Ordinal), "Missing RailOS marker.");
        True(contents.Contains("Synthetic West 1\0\nSynthetic West 1\0", StringComparison.Ordinal),
            "Platform name was not exported as an operational RailOS timing point.");
        var validation = new RailOsDevValidator().Validate(first);
        True(validation.IsValid, string.Join("; ", validation.Errors));
        Equal(2, validation.InactiveElements);
        Equal(2, validation.NamedPlatforms);
    });
}

static void DevValidatorPlatformCrossCheck()
{
    var document = new MapInputReader().Read(Fixture("legacy-level.txt"));
    WithTemporaryDirectory(directory =>
    {
        var output = Path.Combine(directory, "mismatched-platform.dev");
        new RailOsDevExporter().Export(document, output);
        var bytes = File.ReadAllBytes(output);
        var expected = System.Text.Encoding.ASCII.GetBytes("Synthetic East 1");
        var replacement = System.Text.Encoding.ASCII.GetBytes("Synthetic West 1");
        var offset = LastIndexOf(bytes, expected);
        True(offset >= 0, "Synthetic inactive platform name was not found.");
        replacement.CopyTo(bytes, offset);
        File.WriteAllBytes(output, bytes);
        var validation = new RailOsDevValidator().Validate(output);
        True(!validation.IsValid, "Validator accepted a mismatched inactive platform name.");
        True(validation.Errors.Any(error => error.Contains("does not match", StringComparison.Ordinal)),
            "Validator did not identify the active/inactive platform mismatch.");

        var orientationOutput = Path.Combine(directory, "wrong-platform-side.dev");
        new RailOsDevExporter().Export(document, orientationOutput);
        var orientationBytes = File.ReadAllBytes(orientationOutput);
        var inactiveHeader = System.Text.Encoding.ASCII.GetBytes("**Inactive elements**\0\n0\n76\n");
        var headerOffset = LastIndexOf(orientationBytes, inactiveHeader);
        True(headerOffset >= 0, "Inactive platform header was not found.");
        orientationBytes[headerOffset + inactiveHeader.Length - 2] = (byte)'8';
        File.WriteAllBytes(orientationOutput, orientationBytes);
        var orientationValidation = new RailOsDevValidator().Validate(orientationOutput);
        True(!orientationValidation.IsValid, "Validator accepted an incompatible platform side.");
        True(orientationValidation.Errors.Any(error => error.Contains("incompatible", StringComparison.Ordinal)),
            "Validator did not identify the incompatible platform side.");
    });
}

static void TimetableDraft()
{
    var document = new MapInputReader().Read(Fixture("legacy-level.txt"));
    WithTemporaryDirectory(directory =>
    {
        var output = Path.Combine(directory, "synthetic.ttb");
        var profiles = new Dictionary<string, TrainPerformanceProfile>(StringComparer.OrdinalIgnoreCase)
        {
            ["COMMUTER"] = new()
            {
                EntrySpeedKph = 0,
                MaximumSpeedKph = 120,
                MassTonnes = 250,
                MaximumBrakeRate = 25,
                PowerAtRailKw = 2500
            }
        };
        var result = new RailOsTimetableExporter().Export(document, output, profiles);
        Equal(1, result.ServicesWritten);
        True(File.ReadAllText(output).Contains("08:00;Snt;5-0 6-0", StringComparison.Ordinal),
            "The generated service did not start on its first named platform.");
        var validation = new RailOsTimetableValidator().Validate(output);
        True(validation.IsValid, string.Join("; ", validation.Errors));
        True(File.ReadAllBytes(output)[^1] == 0, "Timetable must use NUL-delimited entries.");
    });
}

static void ProvenanceReport()
{
    var document = new MapInputReader().Read(Fixture("legacy-level.txt"));
    WithTemporaryDirectory(directory =>
    {
        var report = Path.Combine(directory, "report.json");
        ConversionReportWriter.Write(document, report);
        var text = File.ReadAllText(report);
        True(text.Contains("local-use-only", StringComparison.Ordinal), "Missing local-use-only classification.");
        True(text.Contains(document.Source.Sha256, StringComparison.Ordinal), "Missing source hash.");
    });
}

static void RedistributionRequiresEvidence()
{
    Throws<ArgumentException>(() => new MapInputReader().Read(Fixture("legacy-level.txt"), new()
    {
        LicenseStatus = LicenseStatus.AuthorizedForRedistribution
    }));
    var result = new MapInputReader().Read(Fixture("legacy-level.txt"), new()
    {
        LicenseStatus = LicenseStatus.AuthorizedForRedistribution,
        LicenseExpression = "CC0-1.0",
        AuthorizationEvidence = "Synthetic fixture declaration"
    });
    Equal(LicenseStatus.AuthorizedForRedistribution, result.Source.LicenseStatus);
}

static object? JsonToObject(JsonElement value) => value.ValueKind switch
{
    JsonValueKind.Object => value.EnumerateObject().ToDictionary(item => item.Name, item => JsonToObject(item.Value)),
    JsonValueKind.Array => value.EnumerateArray().Select(JsonToObject).ToArray(),
    JsonValueKind.String => value.GetString(),
    JsonValueKind.Number when value.TryGetInt64(out var number) => number,
    JsonValueKind.Number => value.GetDouble(),
    JsonValueKind.True => true,
    JsonValueKind.False => false,
    _ => null
};

static void WithTemporaryDirectory(Action<string> action)
{
    var directory = Path.Combine(Path.GetTempPath(), "railroute-converter-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    try { action(directory); }
    finally { Directory.Delete(directory, true); }
}

static int LastIndexOf(byte[] source, byte[] value)
{
    for (var index = source.Length - value.Length; index >= 0; index--)
        if (source.AsSpan(index, value.Length).SequenceEqual(value))
            return index;
    return -1;
}

static void True(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"Expected {expected}; got {actual}."); }
static void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}.");
}
