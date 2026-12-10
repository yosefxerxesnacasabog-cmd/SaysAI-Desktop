using SaysAI.EvidenceFixtures;

if (args.Length != 5)
{
    Console.Error.WriteLine("Usage: <class UUID> <assessment UUID> <understanding criterion UUID> <clarity criterion UUID> <output directory>");
    return 1;
}
if (!Guid.TryParse(args[0], out var classId) || !Guid.TryParse(args[1], out var assessmentId) ||
    !Guid.TryParse(args[2], out var understandingId) || !Guid.TryParse(args[3], out var clarityId) ||
    new[] { classId, assessmentId, understandingId, clarityId }.Any(id => id == Guid.Empty) ||
    new[] { classId, assessmentId, understandingId, clarityId }.Distinct().Count() != 4)
{
    Console.Error.WriteLine("Supply distinct nonempty UUIDs obtained from the teacher assessment workflow.");
    return 1;
}
var cases = EvidenceFixtureFactory.Cases(EvidenceFixtureFactory.Bind(classId, assessmentId, understandingId, clarityId));
Directory.CreateDirectory(args[4]);
foreach (var (name, json) in cases)
    File.WriteAllText(Path.Combine(args[4], name + ".json"), json);
Console.WriteLine($"Generated {cases.Count} fixture files. Binding does not prove database ownership or reference validity.");
return 0;
