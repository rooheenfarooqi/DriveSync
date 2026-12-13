using DriveSync.Core.Accounts;
using DriveSync.Core.Indexing;
using Xunit;

namespace DriveSync.Tests;

/// <summary>
/// The end of the file-access flow: a folder someone approves is indexed under their account, its files
/// appear only in their results, and removing it takes them out again.
/// </summary>
public class SharedFolderTests : IDisposable
{
    private readonly TempDatabase _db = new();
    private readonly string _organisation;
    private readonly string _saraFolder;
    private readonly string _hinaFolder;

    public SharedFolderTests()
    {
        _organisation = NewFolder("Company", "Company Handbook.txt", "Budget 2026.txt");
        _saraFolder = NewFolder("Sara", "Sara Notes.txt", "Budget draft.txt");
        _hinaFolder = NewFolder("Hina", "Hina Notes.txt", "Budget review.txt");
    }

    private string NewFolder(string name, params string[] files)
    {
        string path = Path.Combine(_db.Folder, name);
        Directory.CreateDirectory(path);
        foreach (string file in files) File.WriteAllText(Path.Combine(path, file), "DriveSync test content.");
        return path;
    }

    public void Dispose() => _db.Dispose();

    private static async Task<IndexService> StartAsync(string databasePath)
    {
        var service = new IndexService(databasePath);
        await service.StartAsync();
        return service;
    }

    [Fact]
    public async Task A_shared_folder_is_indexed_under_its_owner_and_only_they_see_it()
    {
        AccountService accounts = _db.NewService();
        UserRecord sara = accounts.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);
        UserRecord hina = accounts.AddPerson("Hina Tariq", "hina@example.org", UserRole.User, accounts.Designations[0].Id, "pw-123456");

        using IndexService service = await StartAsync(_db.Path_);
        // The organisation folder everyone searches.
        Task<JobOutcome>? setup = service.TryAddFolder(_organisation, "Company", includeSubfolders: true, types: null);
        if (setup != null) await setup;

        // Each person shares one of their own.
        accounts.AddGrants(sara, new[] { _saraFolder });
        Task<JobOutcome>? saraJob = service.AddSharedFolders(sara.Id, sara.FirstName, new[] { _saraFolder });
        if (saraJob != null) await saraJob;
        accounts.AddGrants(hina, new[] { _hinaFolder });
        Task<JobOutcome>? hinaJob = service.AddSharedFolders(hina.Id, hina.FirstName, new[] { _hinaFolder });
        if (hinaJob != null) await hinaJob;

        string[] Search(string query, int owner) =>
            service.Search(new SearchRequest { Query = query, OwnerUserId = owner, Take = 50 }, recordLookup: false)
                .Ids.Select(id => service.Engine.GetFile(id).Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        string[] forSara = Search("budget", sara.Id);
        Assert.Contains("Budget 2026.txt", forSara);     // organisation
        Assert.Contains("Budget draft.txt", forSara);    // her own
        Assert.DoesNotContain("Budget review.txt", forSara);  // Hina's

        string[] forHina = Search("budget", hina.Id);
        Assert.Contains("Budget 2026.txt", forHina);
        Assert.Contains("Budget review.txt", forHina);
        Assert.DoesNotContain("Budget draft.txt", forHina);

        // The Location filter offers the same folders, and never another person's.
        Assert.Equal(new[] { "Company", $"Sara ({sara.FirstName})" },
            service.FoldersVisibleTo(sara.Id).Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal));

        // Removing the folder takes its files out of that person's results straight away.
        accounts.RemoveGrant(sara, _saraFolder);
        service.RemoveSharedFolder(sara.Id, _saraFolder);
        Assert.DoesNotContain("Budget draft.txt", Search("budget", sara.Id));
        Assert.Contains("Budget 2026.txt", Search("budget", sara.Id));
        Assert.Empty(accounts.GrantsOf(sara.Id));
    }

    [Fact]
    public async Task Deleting_an_account_takes_its_shared_folders_out_of_search()
    {
        AccountService accounts = _db.NewService();
        accounts.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);
        UserRecord hina = accounts.AddPerson("Hina Tariq", "hina@example.org", UserRole.User, accounts.Designations[0].Id, "pw-123456");

        using IndexService service = await StartAsync(_db.Path_);
        accounts.AddGrants(hina, new[] { _hinaFolder });
        Task<JobOutcome>? job = service.AddSharedFolders(hina.Id, hina.FirstName, new[] { _hinaFolder });
        if (job != null) await job;
        Assert.Contains(service.Folders, f => f.OwnerUserId == hina.Id);

        List<IndexedFolder> removed = service.RemoveFoldersOwnedBy(hina.Id);
        accounts.DeletePerson(hina.Id);

        Assert.Single(removed);
        Assert.DoesNotContain(service.Folders, f => f.OwnerUserId == hina.Id);
        Assert.Empty(service.Search(new SearchRequest { Query = "Hina Notes", Take = 10 }, recordLookup: false).Ids);
    }

    [Fact]
    public async Task Owned_folders_survive_a_restart_and_stay_private()
    {
        AccountService accounts = _db.NewService();
        UserRecord sara = accounts.SignUp("Sara Khan", "sara@example.org", "abcd1234", UserRole.Admin, null);
        UserRecord hina = accounts.AddPerson("Hina Tariq", "hina@example.org", UserRole.User, accounts.Designations[0].Id, "pw-123456");

        using (IndexService first = await StartAsync(_db.Path_))
        {
            accounts.AddGrants(hina, new[] { _hinaFolder });
            Task<JobOutcome>? job = first.AddSharedFolders(hina.Id, hina.FirstName, new[] { _hinaFolder });
            if (job != null) await job;
        }

        // A fresh service reads the saved index, with the owner column intact.
        using IndexService second = await StartAsync(_db.Path_);
        Assert.Contains(second.Folders, f => f.OwnerUserId == hina.Id);
        Assert.Empty(second.Search(new SearchRequest { Query = "Hina Notes", OwnerUserId = sara.Id, Take = 10 }, recordLookup: false).Ids);
        Assert.NotEmpty(second.Search(new SearchRequest { Query = "Hina Notes", OwnerUserId = hina.Id, Take = 10 }, recordLookup: false).Ids);
    }
}
