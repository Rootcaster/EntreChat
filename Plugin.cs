using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace EntreChat;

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

    private readonly WindowSystem windows = new("EntreChat");
    private readonly MainWindow mainWindow;
    private List<(string Name, string Command)>? emotes;

    public Configuration Config { get; }
    public Player Player { get; }

    public Plugin()
    {
        this.Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        this.Config.Choreographies ??= [];
        this.Config.Choreographies.RemoveAll(c => c == null);
        if (this.Config.Choreographies.Count == 0) this.Config.Choreographies.Add(Samples.Create());
        foreach (var c in this.Config.Choreographies) c.Clamp();
        this.Config.TriggerWord ??= "";
        this.Config.Zoom = Math.Clamp(this.Config.Zoom, 2, 60);
        this.Player = new Player(this.Config);

        this.mainWindow = new MainWindow(this);
        this.windows.AddWindow(this.mainWindow);

        // Une lecture était en cours au dernier arrêt (plantage du jeu ou du plugin) : on rouvre la fenêtre pour proposer la reprise.
        if (this.Player.TryGetInterrupted(out _, out _, out _)) this.mainWindow.IsOpen = true;

        var info = new CommandInfo(this.OnCommand) { HelpMessage = "Ouvre la frise de chorégraphie." };
        CommandManager.AddHandler(Command, info);
        CommandManager.AddHandler(CommandShort, info);

        PluginInterface.UiBuilder.Draw += this.windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += this.mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += this.mainWindow.Toggle;
        Framework.Update += this.OnUpdate;
        ChatGui.ChatMessage += this.OnChat;
    }

    /// <summary>Emotes du jeu, lues dans ses données : nom affiché et commande.</summary>
    public List<(string Name, string Command)> Emotes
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
                    if (cmd.StartsWith('/')) this.emotes.Add((name, cmd));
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

    public void Dispose()
    {
        ChatGui.ChatMessage -= this.OnChat;
        Framework.Update -= this.OnUpdate;
        PluginInterface.UiBuilder.Draw -= this.windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= this.mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= this.mainWindow.Toggle;
        CommandManager.RemoveHandler(Command);
        CommandManager.RemoveHandler(CommandShort);
        this.windows.RemoveAllWindows();
        this.Player.Halt();
        this.Config.Save();
    }

    private void OnCommand(string command, string args) => this.mainWindow.Toggle();

    private void OnUpdate(IFramework framework) => this.Player.Update();

    private void OnChat(IHandleableChatMessage message)
    {
        if (this.Player.Armed) this.Player.OnChat(message.Message.TextValue);
    }
}
