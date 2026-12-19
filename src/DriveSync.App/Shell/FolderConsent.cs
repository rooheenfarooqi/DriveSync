using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DriveSync.App.Shell;

/// <summary>What the Windows consent step ended with.</summary>
public enum ConsentOutcome
{
    /// <summary>Windows gave DriveSync at least one of the folders and it can really be read.</summary>
    Granted,

    /// <summary>The person pressed Cancel in the Windows picker.</summary>
    Cancelled,

    /// <summary>Windows or the Windows privacy setting refused access to every folder.</summary>
    Refused,
}

/// <summary>The result of the Windows consent step: what was approved, and why anything was left out.</summary>
public sealed record ConsentResult(ConsentOutcome Outcome, IReadOnlyList<string> Approved, string? Reason = null);

/// <summary>
/// Step 3 of the file-access flow: the real Windows permission, not a DriveSync screen.
///
/// Each folder the person ticked is confirmed in the Windows folder picker (IFileOpenDialog with
/// FOS_PICKFOLDERS, as the design's implementation notes ask for), and DriveSync then checks it can
/// actually read the folder. If Windows refuses — a denied folder, or the "File system" privacy
/// setting turned off for a packaged build — the flow goes to "Access wasn't granted".
/// </summary>
public static class FolderConsent
{
    /// <summary>
    /// Confirms each folder with Windows in turn. The picker opens at the folder, so a person only has
    /// to press Select Folder; picking a different one is allowed and that is what gets approved.
    /// </summary>
    public static ConsentResult Confirm(Window owner, IReadOnlyList<string> requested)
    {
        var approved = new List<string>();
        string? reason = null;
        foreach (string folder in requested)
        {
            string? picked = PickFolder(owner, folder, $"Let DriveSync read “{System.IO.Path.GetFileName(folder.TrimEnd('\\'))}”?");
            if (picked == null) continue;
            if (CanRead(picked, out string? why))
            {
                if (!approved.Any(p => string.Equals(p, picked, StringComparison.OrdinalIgnoreCase)))
                    approved.Add(picked);
            }
            else
            {
                reason ??= why;
            }
        }
        if (approved.Count > 0) return new ConsentResult(ConsentOutcome.Granted, approved);
        return new ConsentResult(reason != null ? ConsentOutcome.Refused : ConsentOutcome.Cancelled, approved, reason);
    }

    /// <summary>"Share another folder": one picker, no folder suggested.</summary>
    public static string? PickOne(Window owner, string? startAt = null) =>
        PickFolder(owner, startAt, "Choose a folder DriveSync may read");

    /// <summary>
    /// Opens the Windows folder picker. Uses IFileOpenDialog with FOS_PICKFOLDERS on Windows Vista and
    /// later, and falls back to FolderBrowserDialog if the shell dialog can't be created.
    /// </summary>
    private static string? PickFolder(Window owner, string? startAt, string title)
    {
        IntPtr handle = owner.IsLoaded ? new WindowInteropHelper(owner).Handle : IntPtr.Zero;
        try
        {
            return PickWithShellDialog(handle, startAt, title);
        }
        catch (Exception ex) when (ex is COMException or NotSupportedException or InvalidCastException)
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = title,
                UseDescriptionForTitle = true,
                SelectedPath = startAt ?? "",
                ShowNewFolderButton = false,
            };
            return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dialog.SelectedPath : null;
        }
    }

    /// <summary>
    /// Reads one name from the folder. That is the moment Windows really decides: a folder the account
    /// can't read, or a packaged build whose File system privacy setting is off, throws here.
    /// </summary>
    public static bool CanRead(string folder, out string? reason)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                reason = "That folder isn't there any more.";
                return false;
            }
            using IEnumerator<string> entries = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
            entries.MoveNext();
            reason = null;
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            reason = "Windows didn't allow DriveSync to read that folder. " +
                     "Check Settings › Privacy & security › File system and make sure DriveSync is allowed.";
            return false;
        }
        catch (Exception ex) when (ex is IOException or System.Security.SecurityException)
        {
            reason = "Windows didn't allow DriveSync to read that folder right now.";
            return false;
        }
    }

    // ------------------------------------------------------------------
    // IFileOpenDialog (the modern Windows folder picker)
    // ------------------------------------------------------------------

    private const uint FOS_PICKFOLDERS = 0x00000020;
    private const uint FOS_FORCEFILESYSTEM = 0x00000040;
    private const uint FOS_PATHMUSTEXIST = 0x00000800;
    private const uint SIGDN_FILESYSPATH = 0x80058000;
    private const int ERROR_CANCELLED = unchecked((int)0x800704C7);

    private static string? PickWithShellDialog(IntPtr owner, string? startAt, string title)
    {
        var dialog = (IFileOpenDialog)new FileOpenDialogRcw();
        try
        {
            dialog.GetOptions(out uint options);
            dialog.SetOptions(options | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
            dialog.SetTitle(title);
            dialog.SetOkButtonLabel("Allow");
            if (!string.IsNullOrEmpty(startAt) && Directory.Exists(startAt) &&
                SHCreateItemFromParsingName(startAt, IntPtr.Zero, typeof(IShellItem).GUID, out IShellItem? start) == 0 && start != null)
            {
                dialog.SetFolder(start);
                dialog.SetFileName(System.IO.Path.GetFileName(startAt.TrimEnd('\\')));
            }

            int hr = dialog.Show(owner);
            if (hr == ERROR_CANCELLED) return null;
            if (hr != 0) Marshal.ThrowExceptionForHR(hr);

            dialog.GetResult(out IShellItem item);
            item.GetDisplayName(SIGDN_FILESYSPATH, out IntPtr pathPointer);
            try { return Marshal.PtrToStringUni(pathPointer); }
            finally { Marshal.FreeCoTaskMem(pathPointer); }
        }
        finally
        {
            Marshal.ReleaseComObject(dialog);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, in Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem? item);

    [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    private class FileOpenDialogRcw { }

    [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint count, IntPtr filters);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(IShellItem folder);
        void SetFolder(IShellItem folder);
        void GetFolder(out IShellItem folder);
        void GetCurrentSelection(out IShellItem item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem item);
        void AddPlace(IShellItem place, int order);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
        void Close(int result);
        void SetClientGuid(in Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr filter);
    }

    [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog : IFileDialog
    {
        [PreserveSig] new int Show(IntPtr parent);
        new void SetFileTypes(uint count, IntPtr filters);
        new void SetFileTypeIndex(uint index);
        new void GetFileTypeIndex(out uint index);
        new void Advise(IntPtr events, out uint cookie);
        new void Unadvise(uint cookie);
        new void SetOptions(uint options);
        new void GetOptions(out uint options);
        new void SetDefaultFolder(IShellItem folder);
        new void SetFolder(IShellItem folder);
        new void GetFolder(out IShellItem folder);
        new void GetCurrentSelection(out IShellItem item);
        new void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        new void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        new void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        new void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        new void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        new void GetResult(out IShellItem item);
        new void AddPlace(IShellItem place, int order);
        new void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
        new void Close(int result);
        new void SetClientGuid(in Guid guid);
        new void ClearClientData();
        new void SetFilter(IntPtr filter);
        void GetResults(out IntPtr items);
        void GetSelectedItems(out IntPtr items);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr bindContext, in Guid handler, in Guid riid, out IntPtr result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint name, out IntPtr value);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IShellItem other, uint hint, out int order);
    }
}
