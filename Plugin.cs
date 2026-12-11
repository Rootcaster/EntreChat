using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Game.Text;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace EntreChat;

/// <summary>Une emote du jeu : son nom, ses deux commandes, et la durée de son animation lue dans les données du jeu.</summary>
public sealed class EmoteInfo
{
    public string Name = "";
    public string Command = "";
    /// <summary>Commande dans la langue du client (« /danser »).</summary>
    public string Alias = "";
    /// <summary>Clé de l'animation, pour retrouver sa durée.</summary>
    public string TimelineKey = "";
    /// <summary>Vrai : l'animation tourne en boucle jusqu'à ce qu'on bouge.</summary>
    public bool Loop;
    /// <summary>Durée d'un cycle en secondes. -1 = pas encore lue, 0 = inconnue.</summary>
    public float Duration = -1;
}

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/entrechat";
    private const string CommandShort = "/echat";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IPartyList PartyList { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;

    private readonly WindowSystem windows = new("EntreChat");
    private readonly MainWindow mainWindow;
    private readonly StageWindow stageWindow;
    private readonly EchoOverlay overlay;
    private readonly LibraryWindow libraryWindow;
    /// <summary>Numéro de version affiché dans le titre de la fenêtre : « 0.4.1 », sans le dernier zéro.</summary>
    public static string VersionLabel
    {
        get
        {
            var v = typeof(Plugin).Assembly.GetName().Version;
            if (v == null) return "";
            return (v.Revision > 0 ? v.ToString(4) : v.ToString(3)) + " · version de test";
        }
    }

    /// <summary>Liaison avec Penumbra, pour les repères de mod.</summary>
    internal static PenumbraLink Penumbra { get; private set; } = null!;

    private bool tellInterrupted;
    private readonly WizardWindow wizardWindow;
    private readonly GuideWindow guideWindow;
    private readonly GroundOverlay ground;
    private readonly PlanWindow planWindow;
    private List<EmoteInfo>? emotes;

    public Configuration Config { get; }
    public Player Player { get; }

    /// <summary>Fenêtres « Enregistrer » et « Ouvrir » de Dalamud, pour l'export et l'import en fichier.</summary>
    public FileDialogManager FileDialogs { get; } = new();

    public Plugin()
    {
        this.Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        this.Config.Choreographies ??= [];
        this.Config.Choreographies.RemoveAll(c => c == null);
        if (this.Config.Choreographies.Count == 0) this.Config.Choreographies.Add(Samples.Create());
        foreach (var c in this.Config.Choreographies) c.Clamp();
        Library.Sync(this.Config);
        this.Config.ListenConcert = Library.Clean(this.Config.ListenConcert);
        this.Config.Zoom = Math.Clamp(this.Config.Zoom, 2, 60);
        this.Config.EchoSound = Math.Clamp(this.Config.EchoSound, 0, 16);
        Penumbra = new PenumbraLink(PluginInterface);
        this.Player = new Player(this.Config);

        this.mainWindow = new MainWindow(this);
        this.stageWindow = new StageWindow(this);
        this.overlay = new EchoOverlay();
        this.libraryWindow = new LibraryWindow(this);
        this.windows.AddWindow(this.mainWindow);
        this.windows.AddWindow(this.stageWindow);
        this.windows.AddWindow(this.overlay);
        this.windows.AddWindow(this.libraryWindow);
        this.wizardWindow = new WizardWindow(this);
        this.windows.AddWindow(this.wizardWindow);
        this.guideWindow = new GuideWindow(this);
        this.ground = new GroundOverlay(this);
        this.planWindow = new PlanWindow(this);
        this.windows.AddWindow(this.planWindow);
        this.windows.AddWindow(this.guideWindow);
        this.Player.EchoShown += this.overlay.Show;
        this.Player.TopShown += this.overlay.ShowTop;

        // Une lecture était en cours au dernier arrêt (plantage du jeu ou du plugin) : on rouvre la fenêtre pour proposer la reprise.
        // Aucune fenêtre ne s'ouvre toute seule : une lecture interrompue est seulement signalée dans le chat, une fois en jeu.
        this.tellInterrupted = this.Player.TryGetInterrupted(out _, out _, out _);

        var info = new CommandInfo(this.OnCommand) { HelpMessage = "Ouvre la frise de chorégraphie. « /entrechat scene » ouvre la petite fenêtre de scène, « /entrechat biblio » la bibliothèque, « /entrechat guide » le lexique, « /entrechat mascotte » redessine ta mascotte, « /entrechat assistant » l'assistant de création." };
        CommandManager.AddHandler(Command, info);
        CommandManager.AddHandler(CommandShort, info);

        PluginInterface.UiBuilder.Draw += this.Draw;
        PluginInterface.UiBuilder.OpenMainUi += this.mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += this.mainWindow.Toggle;
        Framework.Update += this.OnUpdate;
        ChatGui.ChatMessage += this.OnChat;
    }

    /// <summary>Emotes du jeu, lues dans ses données.</summary>
    public List<EmoteInfo> Emotes
    {
        get
        {
            if (this.emotes != null) return this.emotes;
            this.emotes = [];
            try
            {
                foreach (var e in DataManager.GetExcelSheet<Lumina.Excel.Sheets.Emote>())
                {
                    var name = e.Name.ExtractText();
                    if (name.Length == 0 || e.TextCommand.RowId == 0 || !e.TextCommand.IsValid) continue;
                    var cmd = e.TextCommand.Value.Command.ExtractText();
                    if (!cmd.StartsWith('/')) continue;
                    var info = new EmoteInfo { Name = name, Command = cmd, Alias = e.TextCommand.Value.Alias.ExtractText() };
                    var first = e.ActionTimeline[0];
                    var start = e.ActionTimeline[1];
                    if (first.RowId != 0 && first.IsValid) info.TimelineKey = first.Value.Key.ExtractText();
                    info.Loop = start.RowId != 0 && start.IsValid;
                    this.emotes.Add(info);
                }

                this.emotes = this.emotes.DistinctBy(x => x.Command).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            catch (Exception e)
            {
                Log.Error(e, "Lecture des emotes impossible.");
            }

            return this.emotes;
        }
    }

    /// <summary>Retrouve une emote par sa commande, anglaise ou dans la langue du client.</summary>
    public EmoteInfo? FindEmote(string text)
    {
        text = text.Trim();
        if (text.EndsWith(" motion", StringComparison.Ordinal)) text = text[..^7].Trim();
        if (text.Length == 0) return null;
        if (!text.StartsWith('/')) text = "/" + text;
        return this.Emotes.FirstOrDefault(e =>
            string.Equals(e.Command, text, StringComparison.OrdinalIgnoreCase) || string.Equals(e.Alias, text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Durée d'un cycle de l'animation, en secondes, ou 0 si elle est inconnue.
    /// Elle est écrite dans le fichier de minutage de l'emote : un nombre d'images, à 30 par seconde.
    /// </summary>
    public float EmoteDuration(EmoteInfo e)
    {
        if (e.Duration >= 0) return e.Duration;
        e.Duration = 0;
        try
        {
            if (e.TimelineKey.Length == 0) return 0;
            var file = DataManager.GetFile($"chara/action/{e.TimelineKey}.tmb");
            var data = file?.Data;
            if (data == null || data.Length < 28 || Encoding.ASCII.GetString(data, 12, 4) != "TMDH") return 0;
            var frames = BitConverter.ToInt16(data, 24);
            if (frames is > 0 and < 30 * 600) e.Duration = MathF.Round(frames / 30f, 1);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Durée de l'emote illisible : {Key}", e.TimelineKey);
        }

        return e.Duration;
    }

    public void ToggleStage()
    {
        this.stageWindow.IsOpen = !this.stageWindow.IsOpen;
        this.Config.StageOpen = this.stageWindow.IsOpen;
    }

    public bool StageOpen => this.stageWindow.IsOpen;

    public void ToggleLibrary()
    {
        this.libraryWindow.IsOpen = !this.libraryWindow.IsOpen;
        this.Config.LibraryOpen = this.libraryWindow.IsOpen;
    }

    public bool LibraryOpen => this.libraryWindow.IsOpen;

    public void AskExport() => this.libraryWindow.AskExport();

    /// <summary>Ouvre ou ferme le plan de scène, vu du dessus.</summary>
    public void TogglePlan() => this.planWindow.IsOpen = !this.planWindow.IsOpen;

    public bool PlanOpen => this.planWindow.IsOpen;

    /// <summary>Ouvre ou ferme le guide : le lexique du plugin.</summary>
    public void ToggleGuide() => this.guideWindow.IsOpen = !this.guideWindow.IsOpen;

    /// <summary>Ouvre l'assistant de création, qui range la nouvelle chorégraphie dans ce dossier.</summary>
    public void OpenWizard(string folder) => this.wizardWindow.Begin(folder);

    public MainWindow Main => this.mainWindow;

    public void OpenMain() => this.mainWindow.IsOpen = true;

    public void Dispose()
    {
        this.Player.EchoShown -= this.overlay.Show;
        this.Player.TopShown -= this.overlay.ShowTop;
        ChatGui.ChatMessage -= this.OnChat;
        Framework.Update -= this.OnUpdate;
        PluginInterface.UiBuilder.Draw -= this.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= this.mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= this.mainWindow.Toggle;
        CommandManager.RemoveHandler(Command);
        CommandManager.RemoveHandler(CommandShort);
        this.windows.RemoveAllWindows();
        this.FileDialogs.Reset();
        this.Player.Halt();
        this.Config.StageOpen = this.stageWindow.IsOpen;
        this.Config.LibraryOpen = this.libraryWindow.IsOpen;
        this.Config.Save();
    }

    private void Draw()
    {
        // Rien à l'écran-titre ni au choix du personnage : les fenêtres (dont la reprise d'une lecture
        // interrompue) n'apparaissent qu'une fois en jeu.
        if (!ClientState.IsLoggedIn) return;

        try
        {
            this.ground.Draw(this.mainWindow.IsOpen ? this.mainWindow.SelectedCue : null, this.mainWindow.IsOpen);
        }
        catch (Exception e)
        {
            Log.Error(e, "Marques au sol impossibles à dessiner.");
        }

        this.windows.Draw();
        this.FileDialogs.Draw();
    }

    private void OnCommand(string command, string args)
    {
        var arg = args.Trim().ToLowerInvariant();
        if (arg is "scene" or "scène") this.ToggleStage();
        else if (arg is "guide" or "lexique" or "aide") this.ToggleGuide();
        else if (arg is "plan") this.TogglePlan();
        else if (arg is "mascotte" or "redraw mascotte")
            Player.Print(!Penumbra.Available ? "Penumbra ne répond pas." : Penumbra.RedrawMinion() ? "Mascotte redessinée." : "Aucune mascotte sortie.");
        else if (arg is "assistant") this.OpenWizard(this.Config.ActiveChoreography.Folder);
        else if (arg is "biblio" or "bibliotheque" or "bibliothèque") this.ToggleLibrary();
        else this.mainWindow.Toggle();
    }

    private void OnUpdate(IFramework framework)
    {
        if (this.tellInterrupted && ClientState.IsLoggedIn && ObjectTable[0] != null)
        {
            this.tellInterrupted = false;
            if (this.Player.TryGetInterrupted(out var c, out _, out _))
                Player.Print($"Lecture interrompue : « {c.Name} ». Ouvre /entrechat pour la reprendre ou l'ignorer.");
        }

        this.Player.Update();
    }

    private void OnChat(IHandleableChatMessage message)
    {
        if (!this.Player.Listening) return;
        var text = message.Message.TextValue;

        // Nos propres messages citent les mots de départ et de pause : ils ne doivent rien déclencher.
        if (text.StartsWith("[EntreChat]", StringComparison.Ordinal)) return;

        // Les signaux de concert ne comptent que dans le canal Groupe : personne d'autre ne peut lancer ou arrêter le spectacle.
        if (message.LogKind is not (XivChatType.Party or XivChatType.CrossParty)) return;
        this.Player.OnChat(text);
    }
}
