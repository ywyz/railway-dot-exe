using System.Text;
using System.Text.Json;
using MessagePack;
using MessagePack.Resolvers;
using RailRouteConverter;

var tests = new (string Name, Action Run)[]
{
    ("legacy metadata, topology and timetable", LegacyMap),
    ("legacy JSON metadata header", LegacyJsonMetadata),
    ("legacy track alphabet and signal overlay", LegacyTrackAlphabet),
    ("legacy signal direction pairs and visible platform labels", LegacySignalDirectionsAndLabels),
    ("MessagePack-CSharp Lz4BlockArray", SavedMapLz4),
    ("SavedGame 2.3 modelObjectData", SavedGame23ModelData),
    ("SavedGame platforms, signals and contract timetable", SavedGameOperationalSemantics),
    ("invalid saved map rejected", InvalidSavedMap),
    ("file size boundary", FileSizeBoundary),
    ("deterministic RailOS dev draft", DeterministicDev),
    ("RailOS track catalog covers diagonal and junction tags", RailOsTrackCatalogCoverage),
    ("RailOS loose diagonal export remains reciprocal", LooseDiagonalDev),
    ("RailOS dev validator rejects broken reciprocal links", DevValidatorBrokenReciprocalLink),
    ("RailOS dev validator rejects unknown active tags", DevValidatorUnknownTag),
    ("high-degree RailOS junction is split with reciprocal links", HighDegreeJunctionSplit),
    ("unsupported RailOS connection mask returns an error diagnostic", UnsupportedDevConnectionMask),
    ("RailOS dev validator cross-checks inactive platforms", DevValidatorPlatformCrossCheck),
    ("explicit-profile RailOS timetable draft", TimetableDraft),
    ("local-use-only provenance report", ProvenanceReport),
    ("redistribution requires evidence", RedistributionRequiresEvidence),
    ("conversion project round trip and application", ConversionProjectRoundTrip),
    ("conversion project path traversal rejected", ProjectPathTraversalRejected),
    ("conversion project symlink traversal rejected", ProjectSymlinkTraversalRejected),
    ("conversion project input hash mismatch rejected", ProjectHashMismatchRejected),
    ("conversion project strict schema and size limit", ProjectStrictSchemaAndSizeLimit),
    ("deterministic report and topology preview", DeterministicArtifacts),
    ("HTML and SVG output encode hostile text", ArtifactXssSafety),
    ("report baseline produces diagnostic delta", ReportBaselineDifference),
    ("project artifacts refuse overwrite and preview is bounded", ArtifactSafetyLimits)
};
var failures = 0;
var skipped = 0;
foreach (var test in tests)
{
    try { test.Run(); Console.WriteLine($"PASS {test.Name}"); }
    catch (SkipTestException ex) { skipped++; Console.WriteLine($"SKIP {test.Name}: {ex.Message}"); }
    catch (Exception ex) { failures++; Console.Error.WriteLine($"FAIL {test.Name}: {ex}"); }
}
Console.WriteLine($"{tests.Length - failures - skipped}/{tests.Length} tests passed; {skipped} skipped.");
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
    Equal("1", result.Topology.Services[0].Stops[0].Platform);
    Equal(new TimeOnly(8, 0), result.Topology.Services[0].Stops[0].Arrival);
    Equal(new TimeOnly(8, 0, 30), result.Topology.Services[0].Stops[0].Departure);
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
        Equal(2, validation.TextElements);
    });
}

static void LegacySignalDirectionsAndLabels() => WithTemporaryDirectory(directory =>
{
    var input = Path.Combine(directory, "level.txt");
    File.WriteAllText(input,
        "{\"GameVersion\":\"1.1.20\",\"Name\":\"Directed signals\",\"Uuid\":\"11111111-2222-3333-4444-555555555555\"}\n" +
        "--\u0300--\u0301--_a1_--\n+++stations\na=方向站|x\n+++timetable\n");
    var document = new MapInputReader().Read(input);
    var signals = document.Topology.Nodes.Where(node => node.Kind == TrackNodeKind.Signal).OrderBy(node => node.Position.X).ToList();
    Equal(2, signals.Count);
    Equal(new GridVector(-1, 0), signals[0].SignalTravel);
    Equal(new GridVector(1, 0), signals[1].SignalTravel);

    var output = Path.Combine(directory, "directed.dev");
    new RailOsDevExporter().Export(document, output);
    var contents = File.ReadAllText(output);
    True(contents.Contains($"\n69\n{signals[0].Position.X}\n0\n0\n0\n100\n", StringComparison.Ordinal),
        "Westbound legacy signal was not exported with RailOS tag 69.");
    True(contents.Contains($"\n68\n{signals[1].Position.X}\n0\n0\n0\n100\n", StringComparison.Ordinal),
        "Eastbound legacy signal was not exported with RailOS tag 68.");
    var validation = new RailOsDevValidator().Validate(output);
    True(validation.IsValid, string.Join("; ", validation.Errors));
    Equal(1, validation.TextElements);
});

static void SavedGameOperationalSemantics() => WithTemporaryDirectory(directory =>
{
    static Dictionary<string, object?> Ref(string value) => new() { ["NameReference"] = value };
    static Dictionary<string, object?> Node(string name, Dictionary<string, object?> data) => new()
    {
        ["Name"] = name,
        ["RailNetworkData"] = new object?[] { 0, data }
    };

    const string leftTrack = "Node:Track:0,0-2,0:0";
    const string rightTrack = "Node:Track:2,0-4,0:0";
    var payload = new Dictionary<string, object?>
    {
        ["gameVersion"] = "2.2.5",
        ["savedNodeRepository"] = new Dictionary<string, object?>
        {
            ["nodes"] = new object?[]
            {
                Node(leftTrack, new() { ["bendingGridPoints"] = new object?[] { new object?[] { 0, 0 }, new object?[] { 2, 0 } } }),
                Node(rightTrack, new() { ["bendingGridPoints"] = new object?[] { new object?[] { 2, 0 }, new object?[] { 4, 0 } } }),
                Node("Node:Semaphore:2:0", new()
                {
                    ["gridPoint"] = new object?[] { 2, 0 },
                    ["connections"] = new object?[] { Ref(rightTrack), Ref(leftTrack) },
                    ["facing"] = new Dictionary<string, object?> { ["dir"] = new object?[] { 0, 1 } }
                }),
                Node("Node:Platform:3:0", new()
                {
                    ["gridPoint"] = new object?[] { 3, 0 },
                    ["station"] = new Dictionary<string, object?> { ["name"] = "合成站" },
                    ["stationNumber"] = 1
                })
            }
        },
        ["savedStationRepository"] = new Dictionary<string, object?>
        {
            ["savedStations"] = new object?[]
            {
                new Dictionary<string, object?>
                {
                    ["stationData"] = new Dictionary<string, object?>
                    {
                        ["name"] = "合成站",
                        ["platformsData"] = new object?[]
                        {
                            new Dictionary<string, object?> { ["platformNum"] = 1, ["trackRef"] = Ref(rightTrack) }
                        }
                    }
                }
            }
        },
        ["savedContractController"] = new Dictionary<string, object?>
        {
            ["contracts"] = new object?[]
            {
                new Dictionary<string, object?>
                {
                    ["uuid"] = "contract-1", ["contractNumberAsString"] = "G1001", ["trainType"] = 1,
                    ["maxSpeed"] = 200, ["maxCount"] = 1,
                    ["legs"] = new object?[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["serviceCode"] = "G1001",
                            ["schedule"] = new object?[]
                            {
                                new Dictionary<string, object?>
                                {
                                    ["from"] = TimeSpan.FromHours(8).Ticks,
                                    ["to"] = TimeSpan.FromHours(8).Add(TimeSpan.FromMinutes(2)).Ticks,
                                    ["stationReference"] = new Dictionary<string, object?> { ["name"] = "合成站" },
                                    ["track"] = new object?[] { 1, Ref(rightTrack) }
                                }
                            }
                        }
                    }
                }
            }
        }
    };
    var options = MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance)
        .WithCompression(MessagePackCompression.Lz4BlockArray);
    var input = Path.Combine(directory, "savedMap.bytes");
    File.WriteAllBytes(input, MessagePackSerializer.Serialize(payload, options));
    var document = new MapInputReader().Read(input);
    var signal = document.Topology.Nodes.Single(node => node.Kind == TrackNodeKind.Signal);
    Equal(new GridVector(1, 0), signal.SignalTravel);
    var platform = document.Topology.Nodes.Single(node => node.Platform == "1");
    Equal("合成站", platform.Name);
    Equal(1, document.Topology.Services.Count);
    var service = document.Topology.Services[0];
    Equal("IC", service.TrainType);
    Equal("1", service.Stops[0].Platform);
    Equal(new TimeOnly(8, 0), service.Stops[0].Arrival);
    Equal(new TimeOnly(8, 2), service.Stops[0].Departure);
    True(document.Diagnostics.Any(diagnostic => diagnostic.Code == "RR_SAVEDMAP_CONTRACT_TIMETABLE_READ"),
        "Saved contract timetable was not reported.");
});

static void RailOsTrackCatalogCoverage()
{
    var expected = new (RailOsTrackDirection Directions, int Tag)[]
    {
        (RailOsTrackDirection.Left | RailOsTrackDirection.Right, 1),
        (RailOsTrackDirection.Up | RailOsTrackDirection.Down, 2),
        (RailOsTrackDirection.Right | RailOsTrackDirection.Down, 3),
        (RailOsTrackDirection.Left | RailOsTrackDirection.Down, 4),
        (RailOsTrackDirection.Up | RailOsTrackDirection.Right, 5),
        (RailOsTrackDirection.Up | RailOsTrackDirection.Left, 6),
        (RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft, 18),
        (RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight, 19),
        (RailOsTrackDirection.DownLeft | RailOsTrackDirection.Right, 20),
        (RailOsTrackDirection.Left | RailOsTrackDirection.DownRight, 21),
        (RailOsTrackDirection.UpLeft | RailOsTrackDirection.Right, 22),
        (RailOsTrackDirection.Left | RailOsTrackDirection.UpRight, 23),
        (RailOsTrackDirection.UpRight | RailOsTrackDirection.Down, 24),
        (RailOsTrackDirection.UpLeft | RailOsTrackDirection.Down, 25),
        (RailOsTrackDirection.Up | RailOsTrackDirection.DownRight, 26),
        (RailOsTrackDirection.Up | RailOsTrackDirection.DownLeft, 27),
        (RailOsTrackDirection.Right, 60),
        (RailOsTrackDirection.Left, 61),
        (RailOsTrackDirection.Up, 62),
        (RailOsTrackDirection.Down, 63),
        (RailOsTrackDirection.DownRight, 64),
        (RailOsTrackDirection.DownLeft, 65),
        (RailOsTrackDirection.UpRight, 66),
        (RailOsTrackDirection.UpLeft, 67),
        (RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.Up, 7),
        (RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.Down, 9),
        (RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.Left, 11),
        (RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.Right, 12),
        (RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.UpRight, 28),
        (RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.UpLeft, 29),
        (RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.DownRight, 30),
        (RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.DownLeft, 31),
        (RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.UpLeft, 32),
        (RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.UpRight, 33),
        (RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.DownLeft, 34),
        (RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.DownRight, 35),
        (RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Up, 36),
        (RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Up, 37),
        (RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Down, 38),
        (RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Down, 39),
        (RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Left, 40),
        (RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Right, 41),
        (RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.Left, 42),
        (RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Right, 43),
        (RailOsTrackDirection.Down | RailOsTrackDirection.UpLeft | RailOsTrackDirection.UpRight, 132),
        (RailOsTrackDirection.Left | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownRight, 133),
        (RailOsTrackDirection.Up | RailOsTrackDirection.DownRight | RailOsTrackDirection.DownLeft, 134),
        (RailOsTrackDirection.Right | RailOsTrackDirection.DownLeft | RailOsTrackDirection.UpLeft, 135),
        (RailOsTrackDirection.DownRight | RailOsTrackDirection.Left | RailOsTrackDirection.Up, 136),
        (RailOsTrackDirection.DownLeft | RailOsTrackDirection.Up | RailOsTrackDirection.Right, 137),
        (RailOsTrackDirection.UpLeft | RailOsTrackDirection.Right | RailOsTrackDirection.Down, 138),
        (RailOsTrackDirection.UpRight | RailOsTrackDirection.Down | RailOsTrackDirection.Left, 139),
        (RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.Up | RailOsTrackDirection.Down, 15),
        (RailOsTrackDirection.UpLeft | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft | RailOsTrackDirection.DownRight, 16),
        (RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Up | RailOsTrackDirection.Down, 44),
        (RailOsTrackDirection.Up | RailOsTrackDirection.Down | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft, 45),
        (RailOsTrackDirection.Left | RailOsTrackDirection.Right | RailOsTrackDirection.UpRight | RailOsTrackDirection.DownLeft, 46),
        (RailOsTrackDirection.UpLeft | RailOsTrackDirection.DownRight | RailOsTrackDirection.Left | RailOsTrackDirection.Right, 47)
    };

    foreach (var (directions, expectedTag) in expected)
    {
        True(RailOsTrackCatalog.TrySelectConnectedTag(directions, out var actualTag),
            $"No RailOS tag selected for {directions}.");
        Equal(expectedTag, actualTag);
    }
}

static void LooseDiagonalDev() => WithTemporaryDirectory(directory =>
{
    var document = SyntheticTopology(RailOsTrackDirection.DownLeft | RailOsTrackDirection.Right);
    var output = Path.Combine(directory, "loose-diagonal.dev");
    var result = new RailOsDevExporter().Export(document, output);
    Equal(3, result.ElementsWritten);
    True(result.Diagnostics.All(diagnostic => diagnostic.Severity != DiagnosticSeverity.Error),
        string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
    var contents = File.ReadAllText(output);
    True(contents.Contains("\n0\n20\n0\n0\n", StringComparison.Ordinal),
        "The DownLeft+Right centre cell was not exported as RailOS tag 20.");
    var validation = new RailOsDevValidator().Validate(output);
    True(validation.IsValid, string.Join("; ", validation.Errors));
});

static void LegacyTrackAlphabet() => WithTemporaryDirectory(directory =>
{
    var input = Path.Combine(directory, "level.txt");
    File.WriteAllText(input,
        "{\"GameVersion\":\"1.1.20\",\"Name\":\"Legacy Alphabet\",\"Uuid\":\"11111111-2222-3333-4444-555555555555\"}\n" +
        "-\u0301-\nξ-\n+++stations\n+++timetable\n");
    var result = new MapInputReader().Read(input);
    Equal(4, result.Topology.Nodes.Count);
    Equal(2, result.Topology.Edges.Count);
    Equal(TrackNodeKind.Signal, result.Topology.Nodes.Single(node => node.Position == new GridPoint(0, 0)).Kind);
    True(result.Diagnostics.Any(diagnostic => diagnostic.Code == "RR_LEGACY_TRACK_ALPHABET_MAPPED"),
        "Legacy proprietary glyph mapping was not reported.");
});

static void DevValidatorBrokenReciprocalLink() => WithTemporaryDirectory(directory =>
{
    var document = SyntheticTopology(RailOsTrackDirection.Left | RailOsTrackDirection.Right);
    var output = Path.Combine(directory, "broken.dev");
    new RailOsDevExporter().Export(document, output);
    var contents = File.ReadAllText(output);
    const string validCentre = "\n1\n1\n0\n0\n100\n";
    const string brokenCentre = "\n1\n2\n0\n0\n100\n";
    True(contents.Contains(validCentre, StringComparison.Ordinal), "Synthetic centre tag was not found.");
    File.WriteAllText(output, contents.Replace(validCentre, brokenCentre, StringComparison.Ordinal), Encoding.Latin1);
    var validation = new RailOsDevValidator().Validate(output);
    True(!validation.IsValid, "Validator accepted a DEV with non-reciprocal horizontal/vertical links.");
    True(validation.Errors.Any(error => error.Contains("reciprocal", StringComparison.Ordinal) ||
                                        error.Contains("missing active coordinate", StringComparison.Ordinal)),
        "Validator did not identify the broken track links.");
});

static void DevValidatorUnknownTag() => WithTemporaryDirectory(directory =>
{
    var document = SyntheticTopology(RailOsTrackDirection.Left | RailOsTrackDirection.Right);
    var output = Path.Combine(directory, "unknown-tag.dev");
    new RailOsDevExporter().Export(document, output);
    var contents = File.ReadAllText(output);
    const string validCentre = "\n1\n1\n0\n0\n100\n";
    const string unknownCentre = "\n1\n76\n0\n0\n100\n";
    True(contents.Contains(validCentre, StringComparison.Ordinal), "Synthetic centre tag was not found.");
    File.WriteAllText(output, contents.Replace(validCentre, unknownCentre, StringComparison.Ordinal), Encoding.Latin1);
    var validation = new RailOsDevValidator().Validate(output);
    True(!validation.IsValid, "Validator accepted an unknown active-track tag.");
    True(validation.Errors.Any(error => error.Contains("unknown or non-track speed tag 76", StringComparison.Ordinal)),
        "Validator did not report the unknown active-track tag.");
});

static void UnsupportedDevConnectionMask() => WithTemporaryDirectory(directory =>
{
    var output = Path.Combine(directory, "unsupported.dev");
    var result = new RailOsDevExporter().Export(SyntheticTopology(RailOsTrackDirection.None), output);
    Equal(0, result.ElementsWritten);
    True(!File.Exists(output), "Exporter wrote a partial DEV despite an unsupported connection mask.");
    True(result.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                                              diagnostic.Code == "RAILOS_CONNECTION_MASK_UNSUPPORTED"),
        "Exporter did not return the structured unsupported-mask diagnostic.");
});

static void HighDegreeJunctionSplit() => WithTemporaryDirectory(directory =>
{
    var directions = RailOsTrackDirection.Left | RailOsTrackDirection.Right |
                     RailOsTrackDirection.Up | RailOsTrackDirection.Down |
                     RailOsTrackDirection.UpRight;
    var output = Path.Combine(directory, "split.dev");
    var result = new RailOsDevExporter().Export(SyntheticTopology(directions), output);
    True(result.ElementsWritten > 0, "High-degree junction was not exported.");
    True(result.Diagnostics.Any(diagnostic => diagnostic.Code == "RAILOS_JUNCTION_SPLIT_APPROXIMATE"),
        "Exporter did not report the approximate junction split.");
    True(result.Diagnostics.All(diagnostic => diagnostic.Severity != DiagnosticSeverity.Error),
        string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
    var validation = new RailOsDevValidator().Validate(output);
    True(validation.IsValid, string.Join("; ", validation.Errors));
});

static ConversionDocument SyntheticTopology(RailOsTrackDirection directions)
{
    var evidence = new SourceEvidence("synthetic", "synthetic", null);
    var nodes = new List<TrackNode>
    {
        new() { Id = "centre", Position = new(0, 0), Kind = TrackNodeKind.Plain, Evidence = evidence }
    };
    var edges = new List<TrackEdge>();
    var index = 0;
    foreach (var direction in Enum.GetValues<RailOsTrackDirection>())
    {
        if (direction == RailOsTrackDirection.None || !directions.HasFlag(direction)) continue;
        var (x, y) = direction switch
        {
            RailOsTrackDirection.Left => (-1, 0),
            RailOsTrackDirection.Right => (1, 0),
            RailOsTrackDirection.Up => (0, -1),
            RailOsTrackDirection.Down => (0, 1),
            RailOsTrackDirection.UpLeft => (-1, -1),
            RailOsTrackDirection.UpRight => (1, -1),
            RailOsTrackDirection.DownLeft => (-1, 1),
            RailOsTrackDirection.DownRight => (1, 1),
            _ => throw new InvalidOperationException()
        };
        var id = $"neighbour-{index}";
        nodes.Add(new() { Id = id, Position = new(x, y), Kind = TrackNodeKind.Plain, Evidence = evidence });
        edges.Add(new()
        {
            Id = $"edge-{index}", FromNodeId = "centre", ToNodeId = id,
            Geometry = TrackGeometry.Unknown, Evidence = evidence
        });
        index++;
    }
    return new()
    {
        Source = new()
        {
            InputFileName = "synthetic", InputKind = RailRouteInputKind.Unknown,
            FileSize = 0, Sha256 = new string('0', 64)
        },
        Topology = new() { Nodes = nodes, Edges = edges }
    };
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
        var inactiveMarker = System.Text.Encoding.ASCII.GetBytes("**Inactive elements**\0\n");
        var inactiveOffset = IndexOf(bytes, inactiveMarker);
        var offset = IndexOf(bytes, expected, inactiveOffset + inactiveMarker.Length);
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

        var scaledOutput = Path.Combine(directory, "synthetic-scaled.ttb");
        new RailOsTimetableExporter().Export(document, scaledOutput, profiles,
            new() { Scale = 2, OffsetX = 1, OffsetY = 3 });
        True(File.ReadAllText(scaledOutput).Contains(";Snt;11-3 13-3", StringComparison.Ordinal),
            "Timetable start coordinates did not follow the DEV grid scale and offsets.");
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
        True(!text.Contains("\"topology\"", StringComparison.OrdinalIgnoreCase), "Report embeds the complete topology instead of bounded review data.");
        True(!text.Contains("+++stations", StringComparison.Ordinal), "Report embeds source map text.");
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

static void ConversionProjectRoundTrip() => WithTemporaryDirectory(directory =>
{
    var input = Path.Combine(directory, "level.txt");
    File.Copy(Fixture("legacy-level.txt"), input);
    File.WriteAllText(Path.Combine(directory, "profiles.json"), "{\"profiles\":{}}");
    var source = new MapInputReader().Read(input);
    var first = source.Topology.Nodes.OrderBy(n => n.Id, StringComparer.Ordinal).First(n => !string.IsNullOrWhiteSpace(n.Name));
    var projectPath = Path.Combine(directory, "conversion-project.json");
    var project = ConversionProjectFile.Create(input, projectPath, new()
    {
        Scale = 2,
        OffsetX = 3,
        OffsetY = -4,
        RotationDegrees = 90,
        Padding = 10
    }, "profiles.json") with
    {
        NameOverrides = new Dictionary<string, string> { [first.Id] = "新站名" },
        PlatformOverrides = new Dictionary<string, string> { [first.Id] = "9" },
        Ignore = new() { DiagnosticCodes = ["NOT_PRESENT"] }
    };
    ConversionProjectFile.WriteNew(project, projectPath);
    var loaded = ConversionProjectFile.Load(projectPath);
    Equal("level.txt", loaded.Project.Input.Path);
    Equal(Path.Combine(directory, "profiles.json"), loaded.PerformanceProfilesPath);
    Equal(90, loaded.Project.Grid.RotationDegrees);
    var applied = ConversionProjectApplier.Apply(source, loaded.Project);
    var changed = applied.Document.Topology.Nodes.Single(n => n.Id == first.Id);
    Equal("新站名", changed.Name);
    Equal("9", changed.Platform);
    True(changed.Position.X >= 10 && changed.Position.Y >= 10, "Padding did not bound transformed coordinates.");
    True(applied.Document.Topology.Services.SelectMany(service => service.Stops)
        .Any(stop => stop.Location == "新站名" && stop.Platform == "9"), "Unambiguous station override did not update a timetable stop.");

    var nestedProjectDirectory = Path.Combine(directory, "nested-project");
    Directory.CreateDirectory(nestedProjectDirectory);
    var absoluteProjectPath = Path.Combine(nestedProjectDirectory, "conversion-project.json");
    var absoluteProject = ConversionProjectFile.Create(input, absoluteProjectPath);
    True(Path.IsPathFullyQualified(absoluteProject.Input.Path), "Input outside the project directory was not stored as an absolute reference.");
    ConversionProjectFile.WriteNew(absoluteProject, absoluteProjectPath);
    Equal(Path.GetFullPath(input), ConversionProjectFile.Load(absoluteProjectPath).InputPath);
});

static void ProjectPathTraversalRejected() => WithTemporaryDirectory(directory =>
{
    var projectDirectory = Path.Combine(directory, "project");
    Directory.CreateDirectory(projectDirectory);
    var projectPath = Path.Combine(projectDirectory, "conversion-project.json");
    var project = new ConversionProject
    {
        Input = new() { Path = "../outside/level.txt", Sha256 = new string('0', 64) }
    };
    ConversionProjectFile.WriteNew(project, projectPath);
    Throws<InvalidDataException>(() => ConversionProjectFile.Load(projectPath));
    Throws<InvalidDataException>(() => ConversionProjectFile.ResolveOutput(projectDirectory, "../escaped.dev", "output"));
});

static void ProjectSymlinkTraversalRejected() => WithTemporaryDirectory(directory =>
{
    var projectDirectory = Path.Combine(directory, "project");
    var outside = Path.Combine(directory, "outside");
    Directory.CreateDirectory(projectDirectory);
    Directory.CreateDirectory(outside);
    var link = Path.Combine(projectDirectory, "linked");
    if (!TryCreateDirectoryLink(link, outside))
        throw new SkipTestException("platform did not permit creating a test symbolic link or junction");
    try
    {
        Throws<InvalidDataException>(() => ConversionProjectFile.ResolveOutput(projectDirectory, "linked/escaped.dev", "output"));
    }
    finally
    {
        if (Directory.Exists(link)) Directory.Delete(link);
    }
});

static void ProjectHashMismatchRejected() => WithTemporaryDirectory(directory =>
{
    var input = Path.Combine(directory, "level.txt");
    File.Copy(Fixture("legacy-level.txt"), input);
    var projectPath = Path.Combine(directory, "conversion-project.json");
    ConversionProjectFile.WriteNew(ConversionProjectFile.Create(input, projectPath), projectPath);
    File.AppendAllText(input, "\nchanged");
    Throws<InvalidDataException>(() => ConversionProjectFile.Load(projectPath));
});

static void ProjectStrictSchemaAndSizeLimit() => WithTemporaryDirectory(directory =>
{
    var input = Path.Combine(directory, "level.txt");
    File.Copy(Fixture("legacy-level.txt"), input);
    var projectPath = Path.Combine(directory, "conversion-project.json");
    ConversionProjectFile.WriteNew(ConversionProjectFile.Create(input, projectPath), projectPath);
    var json = File.ReadAllText(projectPath);
    File.WriteAllText(projectPath, "{\"unexpected\":true," + json[1..]);
    Throws<InvalidDataException>(() => ConversionProjectFile.Load(projectPath));
    var oversized = Path.Combine(directory, "oversized.json");
    File.WriteAllText(oversized, new string(' ', 1024 * 1024 + 1));
    Throws<InvalidDataException>(() => ConversionProjectFile.Load(oversized));
});

static void DeterministicArtifacts()
{
    var document = new MapInputReader().Read(Fixture("legacy-level.txt"));
    WithTemporaryDirectory(directory =>
    {
        var a = Path.Combine(directory, "a");
        var b = Path.Combine(directory, "b");
        Directory.CreateDirectory(a); Directory.CreateDirectory(b);
        ConversionReportWriter.WriteArtifacts(document, Path.Combine(a, "report.json"), Path.Combine(a, "report.html"));
        ConversionReportWriter.WriteArtifacts(document, Path.Combine(b, "report.json"), Path.Combine(b, "report.html"));
        TopologyPreviewWriter.Write(document, Path.Combine(a, "preview.json"), Path.Combine(a, "preview.svg"));
        TopologyPreviewWriter.Write(document, Path.Combine(b, "preview.json"), Path.Combine(b, "preview.svg"));
        foreach (var file in new[] { "report.json", "report.html", "preview.json", "preview.svg" })
            True(File.ReadAllBytes(Path.Combine(a, file)).SequenceEqual(File.ReadAllBytes(Path.Combine(b, file))), $"{file} is not deterministic.");
    });
}

static void ArtifactXssSafety()
{
    var source = new MapInputReader().Read(Fixture("legacy-level.txt"));
    var malicious = "<script>alert(&quot;x&quot;)</script><img src=x onerror=alert(1)>";
    var first = source.Topology.Nodes[0] with { Name = malicious, Platform = "<&\"'" };
    var document = source with
    {
        Source = source.Source with { MapName = malicious },
        Topology = source.Topology with { Nodes = [first, .. source.Topology.Nodes.Skip(1)] },
        Diagnostics = [.. source.Diagnostics, new(DiagnosticSeverity.Warning, "XSS_TEST", malicious, malicious, malicious)]
    };
    WithTemporaryDirectory(directory =>
    {
        var json = Path.Combine(directory, "report.json");
        var html = Path.Combine(directory, "report.html");
        var previewJson = Path.Combine(directory, "preview.json");
        var svg = Path.Combine(directory, "preview.svg");
        ConversionReportWriter.WriteArtifacts(document, json, html);
        TopologyPreviewWriter.Write(document, previewJson, svg);
        var htmlText = File.ReadAllText(html);
        var svgText = File.ReadAllText(svg);
        True(!htmlText.Contains("<script>", StringComparison.OrdinalIgnoreCase), "Report contains an executable script element.");
        True(!htmlText.Contains("<img src=x", StringComparison.OrdinalIgnoreCase), "Report contains an injected image element.");
        True(!svgText.Contains("<script>", StringComparison.OrdinalIgnoreCase), "Preview contains an executable script element.");
        using var xml = System.Xml.XmlReader.Create(svg, new() { DtdProcessing = System.Xml.DtdProcessing.Prohibit });
        while (xml.Read()) { }
        using var parsed = JsonDocument.Parse(File.ReadAllText(previewJson));
        True(parsed.RootElement.GetProperty("nodes").EnumerateArray().Any(node =>
            node.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String && name.GetString() == malicious),
            "Preview JSON did not preserve text as data.");
    });
}

static void ReportBaselineDifference()
{
    var source = new MapInputReader().Read(Fixture("legacy-level.txt"));
    WithTemporaryDirectory(directory =>
    {
        var baseline = Path.Combine(directory, "baseline.json");
        ConversionReportWriter.Write(source, baseline);
        var changed = source with
        {
            Diagnostics = [.. source.Diagnostics, new(DiagnosticSeverity.Warning, "NEW_WARNING", "Regression warning")]
        };
        var report = ConversionReportWriter.Build(changed, baselineReportPath: baseline);
        True(report.DifferenceFromBaseline is not null, "Missing baseline difference.");
        Equal(1, report.DifferenceFromBaseline!.WarningCountChange);
        True(report.DifferenceFromBaseline.Diagnostics.Any(d => d.Code == "NEW_WARNING" && d.Change == 1), "Missing diagnostic-code delta.");
    });
}

static void ArtifactSafetyLimits()
{
    var document = new MapInputReader().Read(Fixture("legacy-level.txt"));
    WithTemporaryDirectory(directory =>
    {
        var json = Path.Combine(directory, "preview.json");
        var svg = Path.Combine(directory, "preview.svg");
        var preview = TopologyPreviewWriter.Write(document, json, svg, new(MaxNodes: 1, MaxEdges: 1, MaxLabels: 0, MaxSvgWidth: 200, MaxSvgHeight: 200));
        Equal(1, preview.Nodes.Count);
        True(preview.NodesTruncated, "Preview did not report node truncation.");
        Throws<IOException>(() => TopologyPreviewWriter.Write(document, json, Path.Combine(directory, "second.svg")));
        var report = Path.Combine(directory, "report.json");
        ConversionReportWriter.Write(document, report);
        Throws<IOException>(() => ConversionReportWriter.Write(document, report));
    });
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

static int IndexOf(byte[] source, byte[] value, int start = 0)
{
    for (var index = Math.Max(0, start); index <= source.Length - value.Length; index++)
        if (source.AsSpan(index, value.Length).SequenceEqual(value))
            return index;
    return -1;
}

static bool TryCreateDirectoryLink(string link, string target)
{
    try
    {
        Directory.CreateSymbolicLink(link, target);
        return true;
    }
    catch (Exception ex) when (ex is UnauthorizedAccessException or PlatformNotSupportedException or IOException)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("/d");
            startInfo.ArgumentList.Add("/c");
            startInfo.ArgumentList.Add("mklink");
            startInfo.ArgumentList.Add("/J");
            startInfo.ArgumentList.Add(link);
            startInfo.ArgumentList.Add(target);
            using var process = System.Diagnostics.Process.Start(startInfo);
            if (process is null) return false;
            process.WaitForExit(10_000);
            return process.ExitCode == 0 && Directory.Exists(link);
        }
        catch (Exception processException) when (processException is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return false;
        }
    }
}

static void True(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"Expected {expected}; got {actual}."); }
static void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}.");
}

sealed class SkipTestException(string message) : Exception(message);
