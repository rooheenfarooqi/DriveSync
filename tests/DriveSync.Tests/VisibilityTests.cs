using System.Diagnostics;
using DriveSync.Core;
using DriveSync.Core.Indexing;
using Xunit;

namespace DriveSync.Tests;

/// <summary>
/// The rule from the design: everyone sees the organisation folders, plus the folders they shared
/// themselves, and never another person's private folders. It is applied inside the index lookup, so
/// these tests go through the real <see cref="IndexEngine"/> rather than filtering results afterwards.
/// </summary>
public class VisibilityTests
{
    private const int Shared = 1;   // an organisation folder, owner 0
    private const int SaraRoot = 2;
    private const int HinaRoot = 3;
    private const int Sara = 101;
    private const int Hina = 102;

    private static IndexEngine BuildEngine()
    {
        var dirs = new List<ScanDir>
        {
            Dir(@"C:\Company", Shared, "Budget 2026.xlsx", "Company Handbook.pdf"),
            Dir(@"C:\Company\Reports", Shared, "Quarterly Report.docx"),
            Dir(@"C:\Users\Sara\Documents", SaraRoot, "Budget 2026 draft.xlsx", "Sara Notes.txt"),
            Dir(@"C:\Users\Sara\Documents\Private", SaraRoot, "Budget appraisal.docx"),
            Dir(@"C:\Users\Hina\Documents", HinaRoot, "Budget review.xlsx", "Hina Notes.txt"),
        };
        var names = new Dictionary<int, string> { [Shared] = "Company", [SaraRoot] = "Documents (Sara)", [HinaRoot] = "Documents (Hina)" };
        var owners = new Dictionary<int, int> { [Shared] = 0, [SaraRoot] = Sara, [HinaRoot] = Hina };
        return IndexEngine.Build(dirs, names, rootOwners: owners);
    }

    private static ScanDir Dir(string path, int rootId, params string[] files)
    {
        var dir = new ScanDir(path, rootId);
        long now = DateTime.Now.Ticks;
        foreach (string name in files)
            dir.Files.Add(new ScanFile { Name = name, Size = 2048, Modified = now, Created = now, Indexed = now });
        return dir;
    }

    private static string[] Names(IndexEngine engine, string query, int owner, TypeGroup type = TypeGroup.All)
    {
        SearchResult r = engine.Search(new SearchRequest { Query = query, OwnerUserId = owner, Type = type, Take = 50 });
        return r.Ids.Select(id => engine.GetFile(id).Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
    }

    [Fact]
    public void A_person_sees_organisation_folders_and_their_own()
    {
        IndexEngine engine = BuildEngine();
        string[] sara = Names(engine, "budget", Sara);
        Assert.Contains("Budget 2026.xlsx", sara);          // organisation
        Assert.Contains("Budget 2026 draft.xlsx", sara);    // her own
        Assert.Contains("Budget appraisal.docx", sara);     // her own, in a subfolder
        Assert.DoesNotContain("Budget review.xlsx", sara);  // Hina's
    }

    [Fact]
    public void A_person_never_sees_another_persons_private_folders()
    {
        IndexEngine engine = BuildEngine();
        Assert.Empty(Names(engine, "Sara Notes", Hina));
        Assert.Empty(Names(engine, "Hina Notes", Sara));
        Assert.Single(Names(engine, "Sara Notes", Sara));
        Assert.Single(Names(engine, "Hina Notes", Hina));
    }

    [Fact]
    public void The_rule_applies_to_subfolders_of_a_shared_folder()
    {
        IndexEngine engine = BuildEngine();
        Assert.Empty(Names(engine, "appraisal", Hina));
        Assert.Single(Names(engine, "appraisal", Sara));
    }

    [Fact]
    public void An_admin_search_with_no_owner_sees_everything()
    {
        IndexEngine engine = BuildEngine();
        string[] all = Names(engine, "budget", owner: 0);
        Assert.Equal(4, all.Length);
    }

    [Fact]
    public void The_total_count_a_person_sees_is_filtered_too()
    {
        IndexEngine engine = BuildEngine();
        SearchResult sara = engine.Search(new SearchRequest { Query = "notes", OwnerUserId = Sara, Take = 50 });
        Assert.Equal(1, sara.Total);
        SearchResult admin = engine.Search(new SearchRequest { Query = "notes", OwnerUserId = 0, Take = 50 });
        Assert.Equal(2, admin.Total);
    }

    [Fact]
    public void Close_matches_follow_the_rule_as_well()
    {
        IndexEngine engine = BuildEngine();
        // "hna" matches nothing exactly, so the close-match pass runs; it must stay inside what Sara may see.
        SearchResult sara = engine.Search(new SearchRequest { Query = "hnanotes", OwnerUserId = Sara, Take = 50 });
        Assert.DoesNotContain(sara.Ids.Select(id => engine.GetFile(id).Name), n => n.StartsWith("Hina"));
    }

    [Fact]
    public void Files_added_after_the_build_follow_the_rule_too()
    {
        IndexEngine engine = BuildEngine();
        long now = DateTime.Now.Ticks;
        engine.AddOrUpdateFile(@"C:\Users\Hina\Documents\Budget extra.xlsx",
            new ScanFile { Name = "Budget extra.xlsx", Size = 100, Modified = now, Created = now, Indexed = now },
            markNew: true, out _);
        Assert.DoesNotContain("Budget extra.xlsx", Names(engine, "budget", Sara));
        Assert.Contains("Budget extra.xlsx", Names(engine, "budget", Hina));
    }

    [Fact]
    public void The_rule_costs_almost_nothing_at_lookup_time()
    {
        // 60,000 files across one organisation folder and two private ones.
        var dirs = new List<ScanDir>();
        for (int d = 0; d < 300; d++)
        {
            int rootId = d % 3 == 0 ? Shared : d % 3 == 1 ? SaraRoot : HinaRoot;
            string root = rootId == Shared ? @"C:\Company" : rootId == SaraRoot ? @"C:\Users\Sara\Documents" : @"C:\Users\Hina\Documents";
            var dir = new ScanDir($@"{root}\Folder {d}", rootId);
            long now = DateTime.Now.Ticks;
            for (int f = 0; f < 200; f++)
                dir.Files.Add(new ScanFile { Name = $"Report {d}-{f} budget.docx", Size = 1024, Modified = now, Created = now, Indexed = now });
            dirs.Add(dir);
        }
        var names = new Dictionary<int, string> { [Shared] = "Company", [SaraRoot] = "Sara", [HinaRoot] = "Hina" };
        var owners = new Dictionary<int, int> { [Shared] = 0, [SaraRoot] = Sara, [HinaRoot] = Hina };
        IndexEngine engine = IndexEngine.Build(dirs, names, rootOwners: owners);

        var unrestricted = new SearchRequest { Query = "budget", OwnerUserId = 0, Take = 100 };
        var restricted = new SearchRequest { Query = "budget", OwnerUserId = Sara, Take = 100 };
        for (int i = 0; i < 5; i++) { engine.Search(unrestricted); engine.Search(restricted); }

        double Measure(SearchRequest request)
        {
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 20; i++) engine.Search(request);
            return clock.Elapsed.TotalMilliseconds / 20;
        }

        double plain = Measure(unrestricted);
        double filtered = Measure(restricted);
        Assert.True(engine.Search(restricted).Total < engine.Search(unrestricted).Total);
        // One array lookup per candidate: generously, never more than twice the unfiltered time plus a
        // fixed slack, so a regression into a second pass over the results would fail here.
        Assert.True(filtered <= plain * 2 + 3, $"filtered {filtered:F2} ms vs plain {plain:F2} ms");
    }
}
