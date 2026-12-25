using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// The main window. It shows either the list of open studies or the viewer.
class MainForm : AppWindow
{
    public readonly Studies Studies = new Studies(); public Control Page;

    public MainForm(string[] paths)
    {
        Text = Theme.AppName; Font = Theme.Text; BackColor = Theme.Back; ForeColor = Theme.Ink; Size = new Size(Theme.S(1280), Theme.S(820)); MinimumSize = new Size(Theme.S(860), Theme.S(560)); StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;
        var area = Screen.PrimaryScreen.WorkingArea; if (Width > area.Width || Height > area.Height) Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        TakeFiles(this, OpenLater); ShowList();
        if (paths.Length > 0) Shown += (s, e) => BeginInvoke((Action)(() => OpenPaths(paths)));
    }

    // Lets files and folders be dropped on this part of the window
    public static void TakeFiles(Control c, Action<string[]> open)
    {
        c.AllowDrop = true;
        c.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop) && !Busy.Running) e.Effect = DragDropEffects.Copy; };
        c.DragDrop += (s, e) => { var paths = e.Data.GetData(DataFormats.FileDrop) as string[]; if (paths != null) open(paths); };
    }

    void Switch(Control next) { var old = Page; Page = next; Controls.Add(next); next.BringToFront(); if (old != null) { Controls.Remove(old); old.Dispose(); } }

    public void ShowList() { Switch(new StudyListPanel(Studies, this)); }
    public void ShowStudy(Item first, string series = "") { Switch(new ViewerPanel(Studies, Studies.WithOlder(first), this, series)); }

    public void PickFiles() { using (var d = new OpenFileDialog { Multiselect = true, Title = "Open DICOM files or a zip file", Filter = "All files|*.*|DICOM and zip|*.dcm;*.dicom;*.ima;*.zip" }) if (d.ShowDialog(this) == DialogResult.OK) OpenPaths(d.FileNames); }
    public void PickFolder() { using (var d = new FolderBrowserDialog { Description = "Choose a folder, CD or USB drive with scans on it", ShowNewFolderButton = false }) if (d.ShowDialog(this) == DialogResult.OK) OpenPaths(new[] { d.SelectedPath }); }

    // Goes through the window's queue, so Windows Explorer isn't kept waiting while dropped files are read
    public void OpenLater(string[] paths) { BeginInvoke((Action)(() => OpenPaths(paths))); }

    public void OpenPaths(string[] paths)
    {
        if (InvokeRequired || Busy.Running) return;
        OpenResult r = null; var error = Busy.Run(this, "Opening", (say, stop) => r = Studies.Open(paths, say, stop));
        var images = r == null ? new List<Item>() : r.Found.Where(i => i.Frames > 0).ToList();
        // One patient: straight to the newest study, with the others listed for comparison. Several patients: let the reader choose.
        if (images.Count > 0 && images.All(i => Studies.SamePatient(i, images[0]))) ShowStudy(images.OrderByDescending(i => i.StudyDate + i.StudyTime).First(), images.All(i => i.SeriesUid == images[0].SeriesUid) ? images[0].SeriesUid : "");
        else if (r != null && r.Found.Count > 0 || !(Page is ViewerPanel)) ShowList();
        string text = error != null ? error.Message : r.Summary(); if (text != "") Dialog.Tell(this, r != null && r.Found.Count > 0 ? "Some files were left out" : "Nothing opened", text);
    }

    FormWindowState before;
    public void FullScreen()
    {
        bool on = FormBorderStyle != FormBorderStyle.None; if (on) before = WindowState;
        WindowState = FormWindowState.Normal; FormBorderStyle = on ? FormBorderStyle.None : FormBorderStyle.Sizable; WindowState = on ? FormWindowState.Maximized : before;   // leaving "maximized" first makes Windows cover the taskbar too
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        if (keys == (Keys.Control | Keys.O)) { PickFiles(); return true; }
        if (keys == (Keys.Control | Keys.Shift | Keys.O)) { PickFolder(); return true; }
        if (keys == Keys.F11) { FullScreen(); return true; }
        var viewer = Page as ViewerPanel; if (viewer != null && keys == (Keys.Control | Keys.C)) { viewer.CopyPicture(); return true; }
        if (viewer != null && keys == (Keys.Control | Keys.P)) { viewer.Print(); return true; }
        if (viewer != null && (keys & Keys.Modifiers) == 0 && viewer.Key(keys)) return true;
        return base.ProcessCmdKey(ref msg, keys);
    }
}

static class Program
{
    [DllImport("kernel32.dll")] static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    public static void Prepare()
    {
        SetDefaultDllDirectories(0x800);   // load libraries from Windows only, never from the folder the app sits in
        SetProcessDPIAware(); Application.EnableVisualStyles();
    }

    [STAThread]
    static void Main(string[] args)
    {
        Prepare(); Application.SetCompatibleTextRenderingDefault(false);
        Application.ThreadException += (s, e) => { var f = Application.OpenForms.Cast<Form>().FirstOrDefault(); Dialog.Tell(f, "Something went wrong", "The app hit an unexpected problem. Your files are not affected.\n\n" + e.Exception.GetType().Name + " in " + (e.Exception.TargetSite == null ? "" : e.Exception.TargetSite.Name)); };
        Application.Run(new MainForm(args));
    }
}
