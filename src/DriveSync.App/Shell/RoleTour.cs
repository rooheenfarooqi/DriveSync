using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DriveSync.App.Dialogs;
using DriveSync.App.Pages;
using DriveSync.Core.Accounts;
using DriveSync.Core.Indexing;

namespace DriveSync.App.Shell;

/// <summary>
/// Developer tool, the version-2 half of <see cref="ScreenshotTour"/>: renders every new screen and
/// state (sign in, sign up, the file-access flow, the user search page, People, Designations,
/// Access &amp; roles, the user-page settings and the preview) to PNG files, so they can be checked
/// against design/DriveSync-UI-Design-v2.pdf page by page.
///
/// Run with DRIVESYNC_TOUR set to an output folder, DRIVESYNC_DATA to a test database and
/// DRIVESYNC_TOUR_ROLES=1.
/// </summary>
public static class RoleTour
{
    public static bool Active => ScreenshotTour.Active && Environment.GetEnvironmentVariable("DRIVESYNC_TOUR_ROLES") == "1";

    public static async Task RunAsync(MainWindow window)
    {
        try { await RunCoreAsync(window); }
        catch (Exception ex)
        {
            ScreenshotTour.Log("FAILED " + ex);
            App.Quit();
        }
    }

    private static async Task RunCoreAsync(MainWindow window)
    {
        string folder = ScreenshotTour.Folder!;
        Directory.CreateDirectory(folder);

        async Task Shot(string name, int wait = 500)
        {
            await Task.Delay(wait);
            window.UpdateLayout();
            var root = (FrameworkElement)window.Content;
            if (root.ActualWidth < 1 || root.ActualHeight < 1) return;
            var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            var ground = new DrawingVisual();
            using (DrawingContext dc = ground.RenderOpen())
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0c, 0x14, 0x1a)), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            bitmap.Render(ground);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using FileStream file = File.Create(Path.Combine(folder, name + ".png"));
            encoder.Save(file);
            ScreenshotTour.Log("shot " + name);
        }

        async Task ShotOf(string name, FrameworkElement element, int wait = 400)
        {
            await Task.Delay(wait);
            element.UpdateLayout();
            if (element.ActualWidth < 1 || element.ActualHeight < 1) return;
            var bitmap = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(element);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using FileStream file = File.Create(Path.Combine(folder, name + ".png"));
            encoder.Save(file);
            ScreenshotTour.Log("shot " + name);
        }

        AccountService accounts = App.Accounts;

        // ---- 05, 06: Sign in, and the wrong-password state ----
        window.SignOut();
        await Shot("v2-05-signin", 900);
        window.FillSignInForTour("nobody@example.org", "wrong-password");
        await Shot("v2-06-signin-wrong", 600);

        // ---- 07, 08, 09: Sign up as a User, as an Admin, and its validation ----
        window.ShowSignUpForTour();
        await Shot("v2-07-signup-user", 700);
        window.PickSignUpRoleForTour(UserRole.Admin);
        await Shot("v2-08-signup-admin", 500);
        window.SubmitSignUpForTour();
        await Shot("v2-09-signup-validation", 500);

        // An admin account for the management screens. The first one needs no code.
        UserRecord admin = accounts.SignUp("Sara Khan", "sara.khan@example.org", "drivesync1", UserRole.Admin, null);

        // ---- 10–14: the file-access flow ----
        FileAccessFlow.Start(admin, firstRun: false);
        await Shot("v2-10-access-ask", 600);
        window.ClickDialogButtonForTour("Allow Access");
        await Shot("v2-11-access-folders", 500);
        // 13 and 14 are what Windows answers with: cancelled, and granted.
        window.ShowAccessStepForTour("denied");
        await Shot("v2-13-access-denied", 500);
        window.ShowAccessStepForTour("granted");
        await Shot("v2-14-access-granted", 500);
        window.Dialogs.Show(new System.Windows.Controls.Border()).Close();
        accounts.CompleteFileAccess(admin, FileAccessState.Skipped);

        // Index the tour folder as an organisation folder so the search screens have content.
        string? sample = Environment.GetEnvironmentVariable("DRIVESYNC_TOUR_FOLDER");
        if (sample != null && App.Service.Folders.Count == 0)
        {
            App.Service.UpdateSettings(x => x.Onboarded = true);
            Task<JobOutcome>? job = App.Service.TryRunSetup(new[] { new FolderChoice(sample, FolderRules.DefaultName(sample)) });
            if (job != null) await job;
        }
        string query = Environment.GetEnvironmentVariable("DRIVESYNC_TOUR_QUERY") ?? "report";

        // ---- 24: the admin dashboard, now with Management and the account menu ----
        window.EnterApp();
        window.Navigate("home");
        await Shot("v2-24-dashboard", 900);

        // ---- 25, 26: People, and Add a person ----
        window.Navigate("users");
        await Shot("v2-25-people", 700);
        PersonDialog.Add(() => { });
        await Shot("v2-26-add-person", 600);
        window.Dialogs.Show(new System.Windows.Controls.Border()).Close();

        // ---- 27, 28: Designations, and Replace with approved list ----
        window.Navigate("designations");
        await Shot("v2-27-designations", 700);
        ReplaceDesignationsDialog.Show(() => { });
        await Shot("v2-28-replace-designations", 600);
        window.Dialogs.Show(new System.Windows.Controls.Border()).Close();

        // ---- 29: Access & roles ----
        window.Navigate("access");
        await Shot("v2-29-access-roles", 700);

        // ---- 30: Settings → User search page ----
        window.Navigate("preferences");
        await Task.Delay(400);
        window.ScrollSettingsToForTour("userpage");
        await Shot("v2-30-settings-userpage", 700);

        // ---- 15–19, 31: the user search page, previewed exactly as users see it ----
        window.PreviewUserPage();
        await Shot("v2-15-user-home", 900);
        window.SetFindQueryForTour(query);
        await Shot("v2-16-user-results", 1800);
        window.OpenFirstSummaryForTour();
        await Shot("v2-17-user-summary", 1800);
        window.SetFindQueryForTour("qzxvkq");
        await Shot("v2-19-user-noresults", 900);

        window.SetFindQueryForTour(query);
        await Task.Delay(900);
        await Shot("v2-31-preview-as-user", 400);

        // ---- 20, 21: the account menu and the File access dialog ----
        window.OpenAccountMenuForTour();
        if (Controls.FluentMenu.OpenSurface is { } previewMenu) await ShotOf("v2-31b-preview-menu", previewMenu, 600);
        FluentMenuCloseForTour();
        FileAccessDialog.Show();
        await Shot("v2-21-file-access", 600);
        window.Dialogs.Show(new System.Windows.Controls.Border()).Close();
        window.StopPreviewingUserPage();

        // ---- 33: a manager who may view people but not change them ----
        int designation = accounts.Designations.First(d => d.AccessLevel == DesignationLevel.Manager).Id;
        UserRecord manager = accounts.AddPerson("Bilal Ahmed", "bilal.ahmed@example.org", UserRole.User, designation, "drivesync1");
        accounts.CompleteFileAccess(manager, FileAccessState.Granted);
        accounts.SignIn(manager.Email, "drivesync1", rememberMe: false);
        window.EnterApp();
        window.Navigate("users");
        await Shot("v2-33-manager-people", 900);

        // ---- 32: the admin account menu, and the collapsed Management divider ----
        accounts.SignIn(admin.Email, "drivesync1", rememberMe: false);
        window.EnterApp();
        window.Navigate("users");
        window.OpenAccountMenuForTour();
        if (Controls.FluentMenu.OpenSurface is { } adminMenu) await ShotOf("v2-32-admin-account-menu", adminMenu, 600);
        FluentMenuCloseForTour();
        window.CollapseNavForTour(true);
        await Shot("v2-09b-nav-collapsed", 500);
        window.CollapseNavForTour(false);

        // ---- Proof that the search-page settings really drive the user page, not just the controls ----
        accounts.UpdateSearchPage(page =>
        {
            page.Title = "FindIt";
            page.Tagline = "Everything on this PC";
            page.Placeholder = "Type part of a file name";
            page.ShowSummaries = false;
            page.ShowLocation = false;
            page.ShowQuickFilters = false;
            page.Compact = true;
        });
        window.PreviewUserPage();
        await Shot("v2-30b-userpage-settings-off", 900);
        window.SetFindQueryForTour(query);
        await Shot("v2-30c-userpage-compact", 1400);
        window.SetFindQueryForTour("");
        accounts.UpdateSearchPage(page =>
        {
            page.Title = "DriveSync";
            page.Tagline = "Find any file in a blink";
            page.Placeholder = "Search your files by name or folder";
            page.ShowSummaries = true;
            page.ShowLocation = true;
            page.ShowQuickFilters = true;
            page.Compact = false;
        });
        window.StopPreviewingUserPage();

        // ---- 22: a real User who chose Not Now sees the reminder on the home screen ----
        // Creating an account needs the admin back: a manager has no "Add, edit and disable people".
        accounts.SignIn(admin.Email, "drivesync1", rememberMe: false);
        window.EnterApp();
        int employee = accounts.Designations.First(d => d.AccessLevel == DesignationLevel.User).Id;
        UserRecord plain = accounts.AddPerson("Hina Tariq", "hina.tariq@example.org", UserRole.User, employee, "drivesync1");
        accounts.CompleteFileAccess(plain, FileAccessState.Skipped);
        accounts.SignIn(plain.Email, "drivesync1", rememberMe: false);
        window.EnterApp();
        await Shot("v2-22-user-not-shared", 900);
        window.OpenAccountMenuForTour();
        if (Controls.FluentMenu.OpenSurface is { } userMenu) await ShotOf("v2-20-account-menu", userMenu, 600);
        FluentMenuCloseForTour();

        // ---- 23: the user search page in a narrow window ----
        window.Width = 700;
        window.SetFindQueryForTour(query);
        await Shot("v2-23-user-narrow", 1500);

        App.Quit();
    }

    private static void FluentMenuCloseForTour() => Controls.FluentMenu.Close();
}
