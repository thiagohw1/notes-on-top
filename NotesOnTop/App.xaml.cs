using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace NotesOnTop;

public enum HotkeyAction { NewNote, ToggleNotes, SearchNotes }

public partial class App : Application
{
    const string MutexName = "NotesOnTop.SingleInstance.v1";
    const string ShowSignalName = "NotesOnTop.ShowSignal.v1";
    const string QuitSignalName = "NotesOnTop.QuitSignal.v1";

    Mutex? _mutex;
    EventWaitHandle? _signal, _quitSignal;
    TrayIcon? _tray;
    readonly Dictionary<HotkeyAction, GlobalHotkey> _hotkeys = new();
    NotesManagerWindow? _manager;
    readonly List<NoteWindow> _notes = new();
    // notas fechadas ficam só como dados; a janela é criada ao reabrir
    readonly List<NoteData> _closed = new();

    public static App Instance => (App)Current;
    public IReadOnlyList<NoteWindow> OpenNotes => _notes;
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
        // menu da bandeja (WinForms) claro/escuro como o Windows
#pragma warning disable WFO5001
        System.Windows.Forms.Application.SetColorMode(System.Windows.Forms.SystemColorMode.System);
#pragma warning restore WFO5001
        System.Windows.Forms.Application.EnableVisualStyles();
        ApplySystemTheme(force: true);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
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
        Trace("atalhos globais");
        var busy = new List<string>();
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            var hotkey = new GlobalHotkey(() => RunHotkey(action));
            _hotkeys[action] = hotkey;
            if (!hotkey.Register(HotkeyFor(action))) busy.Add(HotkeyFor(action));
        }
        if (busy.Count > 0)
            _tray.ShowTip($"Atalho já usado por outro programa: {string.Join(", ", busy)}. Escolha outro em Atalhos, na bandeja.");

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

    // ---------- atalhos globais ----------

    public string HotkeyFor(HotkeyAction action) => action switch
    {
        HotkeyAction.NewNote => Settings.NewNoteHotkey,
        HotkeyAction.ToggleNotes => Settings.ToggleNotesHotkey,
        _ => Settings.SearchNotesHotkey,
    };

    void RunHotkey(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.NewNote: NewNote(); break;
            case HotkeyAction.ToggleNotes: ToggleAllNotes(); break;
            case HotkeyAction.SearchNotes: ShowManager(); break;
        }
    }

    /// <summary>Troca um atalho global. Retorna false se a combinação já estiver em uso.</summary>
    public bool SetHotkey(HotkeyAction action, string gesture)
    {
        if (!_hotkeys.TryGetValue(action, out var hotkey)) return false;
        if (!hotkey.Register(gesture))
        {
            hotkey.Register(HotkeyFor(action));
            return false;
        }
        switch (action)
        {
            case HotkeyAction.NewNote: Settings.NewNoteHotkey = gesture; break;
            case HotkeyAction.ToggleNotes: Settings.ToggleNotesHotkey = gesture; break;
            default: Settings.SearchNotesHotkey = gesture; break;
        }
        SaveSettings();
        return true;
    }

    // ---------- janela "Todas as notas" e lixeira ----------

    public void ShowManager()
    {
        if (_manager == null)
        {
            _manager = new NotesManagerWindow();
            _manager.Closed += (_, _) => _manager = null;
            _manager.Show();
        }
        _manager.Refresh();
        if (_manager.WindowState == WindowState.Minimized) _manager.WindowState = WindowState.Normal;
        _manager.Activate();
        _manager.FocusSearch();
    }

    /// <summary>Mostra a nota na frente (reabre se estiver fechada).</summary>
    public void ShowNote(NoteData data)
    {
        if (_closed.Contains(data)) { Reopen(data); return; }
        if (_notes.FirstOrDefault(n => n.Data == data) is { } note)
        {
            note.Show();
            note.FocusEditor();
        }
    }

    /// <summary>Exclui uma nota fechada (vai para a lixeira).</summary>
    public void DeleteClosed(NoteData data)
    {
        if (!_closed.Remove(data)) return;
        Storage.DeleteNote(data.Id);
    }

    internal void RestoreFromTrash(Storage.TrashItem item)
    {
        var data = Storage.RestoreFromTrash(item);
        var note = OpenNote(data);
        note.FocusEditor();
    }

    /// <summary>Só para testes: notas fechadas sem passar pela inicialização do app.</summary>
    internal void AddClosedForTests(IEnumerable<NoteData> notes) => _closed.AddRange(notes);

    /// <summary>Esconde todas as notas abertas ou, se já estão escondidas, traz todas de volta.</summary>
    public void ToggleAllNotes()
    {
        if (_notes.Any(n => n.IsVisible)) HideAll();
        else ShowAll();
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
        foreach (var hotkey in _hotkeys.Values) hotkey.Dispose();
        _hotkeys.Clear();
        _tray?.Dispose();
        _tray = null;
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        SaveAll();
        base.OnSessionEnding(e);
    }

    // ---------- tema claro/escuro do Windows ----------

    static readonly Uri FluentLight = new("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Light.xaml");
    static readonly Uri FluentDark = new("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml");
    bool? _systemDark;

    /// <summary>
    /// Troca o estilo Fluent (menus, campos, botões) entre claro e escuro e repinta as notas no tema
    /// "Automático". Chamado na abertura e sempre que o Windows muda de tema.
    /// </summary>
    internal void ApplySystemTheme(bool force = false)
    {
        bool dark = Native.IsSystemDark();
        if (!force && dark == _systemDark) return;
        _systemDark = dark;
        var merged = Resources.MergedDictionaries;
        var fluent = merged.FirstOrDefault(d => d.Source?.OriginalString.Contains("PresentationFramework.Fluent") == true);
        var replacement = new ResourceDictionary { Source = dark ? FluentDark : FluentLight };
        if (fluent != null) merged[merged.IndexOf(fluent)] = replacement;
        else merged.Insert(0, replacement);
        foreach (var note in _notes) note.ApplyTheme();
        Log.Info($"Tema do Windows: {(dark ? "escuro" : "claro")}");
    }

    void OnUserPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color)
            Dispatcher.BeginInvoke(() => ApplySystemTheme());
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _tray?.Dispose();
        base.OnExit(e);
    }
}
