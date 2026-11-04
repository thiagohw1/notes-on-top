using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace NotesOnTop;

public partial class App : Application
{
    const string MutexName = "NotesOnTop.SingleInstance.v1";
    const string ShowSignalName = "NotesOnTop.ShowSignal.v1";
    const string QuitSignalName = "NotesOnTop.QuitSignal.v1";

    Mutex? _mutex;
    EventWaitHandle? _signal, _quitSignal;
    TrayIcon? _tray;
    GlobalHotkey? _hotkey;
    readonly List<NoteWindow> _notes = new();
    // notas fechadas ficam só como dados; a janela é criada ao reabrir
    readonly List<NoteData> _closed = new();

    public static App Instance => (App)Current;
    public IReadOnlyList<NoteData> ClosedNotes => _closed;
    public AppSettings Settings { get; private set; } = new();
    public bool IsQuitting { get; private set; }

    // Diagnóstico da inicialização: último passo executado, lido por um vigia se a abertura demorar.
    static volatile string _startupStep = "";
    static volatile bool _startupDone;
    public static void Trace(string step) { if (!_startupDone) _startupStep = step; }

    protected override void OnStartup(StartupEventArgs e)
    {
        // "--quit" (usado pelo instalador): pede para a instância em execução salvar e fechar.
        bool quitRequest = e.Args.Any(a => a.Equals("--quit", StringComparison.OrdinalIgnoreCase));

        _mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew || quitRequest)
        {
            // Já existe uma instância rodando: pede para ela mostrar as notas (ou fechar) e sai.
            try { EventWaitHandle.OpenExisting(quitRequest ? QuitSignalName : ShowSignalName).Set(); } catch { }
            Shutdown();
            return;
        }

        base.OnStartup(e);
        Log.Info($"Processo {Environment.ProcessId} iniciado: {Environment.ProcessPath} " +
                 $"v{typeof(App).Assembly.GetName().Version}");
        new Thread(() =>
        {
            // vigia: se a inicialização não terminar, registra onde parou
            for (int i = 1; i <= 6 && !_startupDone; i++)
            {
                Thread.Sleep(10_000);
                if (!_startupDone) Log.Error($"Inicialização ainda não terminou após {i * 10} s; último passo: {_startupStep}");
            }
        }) { IsBackground = true }.Start();
        // Renderização por software: com o driver de vídeo genérico do Windows (ou drivers com
        // problema) a pintura parcial por GPU deixava áreas da nota sem cor. Para janelas
        // pequenas como as notas o custo de CPU é desprezível.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        System.Windows.Forms.Application.EnableVisualStyles();
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Erro não tratado", args.Exception);
            args.Handled = true;
        };

        bool firstRun = Storage.IsFirstRun;
        Settings = Storage.LoadSettings();
        if (firstRun) SaveSettings();

        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        _quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, QuitSignalName);
        new Thread(() =>
        {
            var handles = new WaitHandle[] { _signal, _quitSignal };
            while (true)
            {
                if (WaitHandle.WaitAny(handles) == 0) Dispatcher.BeginInvoke(ShowAll);
                else { Dispatcher.BeginInvoke(Quit); return; }
            }
        }) { IsBackground = true }.Start();

        Trace("ícone da bandeja");
        _tray = new TrayIcon(this);
        Trace("atalho global");
        _hotkey = new GlobalHotkey(() => NewNote());
        if (!_hotkey.Register(Settings.NewNoteHotkey))
            _tray.ShowTip($"O atalho {Settings.NewNoteHotkey} já é usado por outro programa. Escolha outro no menu da bandeja.");

        Trace("lendo notas");
        var saved = Storage.LoadNotes();
        int failed = 0;
        foreach (var data in saved)
        {
            if (data.Closed) { _closed.Add(data); continue; }
            // uma nota com problema não pode impedir as outras de abrir
            try { OpenNote(data); }
            catch (Exception ex) { failed++; Log.Error($"Falha ao abrir a nota {data.Id}", ex); }
        }
        _startupDone = true;
        Log.Info($"Início: {saved.Count} notas salvas, {_notes.Count} abertas, {_closed.Count} fechadas, {failed} com erro");
        ImageStore.Cleanup(saved);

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
        Trace($"nota {data.Id[..8]}: Show");
        note.Show();
        Trace($"nota {data.Id[..8]}: aberta");
        return note;
    }

    /// <summary>Fecha a nota: salva, destrói a janela e guarda só os dados. Nota vazia é excluída.</summary>
    public void CloseNote(NoteWindow note)
    {
        if (note.IsEmpty)
        {
            DeleteNote(note);
            return;
        }
        note.Data.Closed = true;
        note.SaveNow();
        _notes.Remove(note);
        note.Destroy();
        _closed.Add(note.Data);
    }

    public void Reopen(NoteData data)
    {
        if (!_closed.Remove(data)) return;
        data.Closed = false;
        var note = OpenNote(data);
        note.FocusEditor();
        note.SaveNow();
    }

    /// <summary>Troca o atalho global. Retorna false se a combinação já estiver em uso.</summary>
    public bool SetNewNoteHotkey(string gesture)
    {
        if (_hotkey == null || !_hotkey.Register(gesture))
        {
            _hotkey?.Register(Settings.NewNoteHotkey);
            return false;
        }
        Settings.NewNoteHotkey = gesture;
        SaveSettings();
        return true;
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
        note.Destroy();
        Storage.DeleteNote(note.Data.Id);
    }

    /// <summary>Traz para a frente as notas abertas (as fechadas ficam em "Notas fechadas").</summary>
    public void ShowAll()
    {
        foreach (var n in _notes)
        {
            n.Show();
            n.Activate();
        }
    }

    public void ReopenAll()
    {
        foreach (var data in _closed.ToList()) Reopen(data);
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
        Log.Info($"Saindo: {_notes.Count} notas abertas, {_closed.Count} fechadas");
        IsQuitting = true;
        SaveAll();
        _hotkey?.Dispose();
        _hotkey = null;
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
