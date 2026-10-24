using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;

namespace NotesOnTop;

public partial class App : Application
{
    const string MutexName = "NotesOnTop.SingleInstance.v1";
    const string SignalName = "NotesOnTop.NewNoteSignal.v1";

    Mutex? _mutex;
    EventWaitHandle? _signal;
    TrayIcon? _tray;
    readonly List<NoteWindow> _notes = new();

    public static App Instance => (App)Current;
    public AppSettings Settings { get; private set; } = new();
    public bool IsQuitting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            // Já existe uma instância rodando: pede para ela criar uma nova nota e sai.
            try { EventWaitHandle.OpenExisting(SignalName).Set(); } catch { }
            Shutdown();
            return;
        }

        base.OnStartup(e);
        ThemeMode = ThemeMode.System;
        System.Windows.Forms.Application.EnableVisualStyles();
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Erro não tratado", args.Exception);
            args.Handled = true;
        };

        bool firstRun = Storage.IsFirstRun;
        Settings = Storage.LoadSettings();
        if (firstRun) SaveSettings();

        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
        new Thread(() =>
        {
            while (_signal.WaitOne()) Dispatcher.BeginInvoke(() => NewNote());
        }) { IsBackground = true }.Start();

        _tray = new TrayIcon(this);

        var saved = Storage.LoadNotes();
        foreach (var data in saved) OpenNote(data);

        if (saved.Count == 0)
        {
            var note = NewNote();
            if (firstRun)
            {
                note.SetWelcomeContent();
                _tray.ShowTip("Notes on Top está na bandeja. Clique com o botão direito no ícone para criar notas.");
            }
        }
    }

    public NoteWindow NewNote()
    {
        var s = Settings;
        var data = new NoteData
        {
            Theme = s.DefaultTheme,
            FontFamily = s.DefaultFontFamily,
            FontSize = s.DefaultFontSize,
            Topmost = s.DefaultTopmost,
            Width = s.DefaultWidth,
            Height = s.DefaultHeight,
        };
        var pos = NextPosition(data.Width, data.Height);
        data.Left = pos.X;
        data.Top = pos.Y;

        var note = OpenNote(data);
        note.FocusEditor();
        note.SaveNow();
        return note;
    }

    NoteWindow OpenNote(NoteData data)
    {
        var note = new NoteWindow(data);
        _notes.Add(note);
        note.Show();
        return note;
    }

    /// <summary>Centro da tela, em cascata para não empilhar notas exatamente no mesmo lugar.</summary>
    Point NextPosition(double width, double height)
    {
        var area = SystemParameters.WorkArea;
        double x = area.Left + (area.Width - width) / 2;
        double y = area.Top + (area.Height - height) / 2;
        for (int i = 0; i < 20; i++)
        {
            double cx = x + i * 28, cy = y + i * 28;
            if (!_notes.Any(n => Math.Abs(n.Left - cx) < 6 && Math.Abs(n.Top - cy) < 6))
                return new Point(cx, cy);
        }
        return new Point(x, y);
    }

    public void DeleteNote(NoteWindow note)
    {
        _notes.Remove(note);
        note.CloseForDelete();
        Storage.DeleteNote(note.Data.Id);
    }

    public void ShowAll()
    {
        foreach (var n in _notes)
        {
            n.Show();
            n.Activate();
        }
    }

    public void HideAll()
    {
        foreach (var n in _notes) n.Hide();
    }

    public void SaveAll()
    {
        foreach (var n in _notes) n.SaveNow();
    }

    public void SaveSettings() => Storage.SaveSettings(Settings);

    public void Quit()
    {
        IsQuitting = true;
        SaveAll();
        _tray?.Dispose();
        _tray = null;
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        SaveAll();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        base.OnExit(e);
    }
}
