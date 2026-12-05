using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace EntreChat;

/// <summary>
/// Petite fenêtre de scène : le temps, la section en cours et les prochains repères.
/// Elle sert aussi de prompteur pour les textes que le joueur tape lui-même.
/// </summary>
public sealed class StageWindow : Window
{
    private static readonly Vector4 Green = new(0.45f, 0.85f, 0.55f, 1f);
    private static readonly Vector4 Red = new(0.95f, 0.45f, 0.45f, 1f);
    private static readonly Vector4 Gold = new(0.90f, 0.72f, 0.35f, 1f);
    private static readonly Vector4 Soft = new(0.62f, 0.67f, 0.73f, 1f);

    private readonly Plugin plugin;

    public StageWindow(Plugin plugin)
        : base("EntreChat · scène###EntreChatStage", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(300, 150),
            MaximumSize = new Vector2(900, 700),
        };
        this.Size = new Vector2(380, 250);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void OnClose()
    {
        this.plugin.Config.StageOpen = false;
        this.plugin.Config.Save();
    }

    public override void Draw()
    {
        var config = this.plugin.Config;
        var player = this.plugin.Player;
        var c = config.ActiveChoreography;
        var pos = player.Position;

        // Le temps, en grand.
        ImGui.SetWindowFontScale(1.7f);
        ImGui.TextColored(player.Playing && !player.Paused ? Green : Soft, Clock(pos));
        ImGui.SetWindowFontScale(1f);
        ImGui.SameLine();
        ImGui.TextColored(Soft, $"/ {Clock(c.Duration)}");
        ImGui.SameLine();
        if (player.Playing && player.CountdownLeft > 0) ImGui.TextColored(Gold, $"départ dans {Math.Ceiling(player.CountdownLeft):0}");
        else if (player.Paused) ImGui.TextColored(Gold, "en pause");
        else if (!player.Playing) ImGui.TextColored(player.Armed ? Gold : Soft, player.Armed ? $"à l'écoute de « {player.Concert} »" : "à l'arrêt");
        else ImGui.TextColored(config.Rehearsal ? Soft : Red, config.Rehearsal ? "répétition" : "EN DIRECT");

        ImGui.ProgressBar((float)Math.Clamp(pos / c.Duration, 0, 1), new Vector2(-1, 6), string.Empty);

        var section = c.Markers.LastOrDefault(m => m.Time <= pos + 0.001);
        var role = c.Roles.Count == 0 ? "" : c.MyRole < 0 ? "rôle à choisir" : c.MyRole == 0 ? "tous les rôles" : c.RoleName(c.MyRole);
        ImGui.TextColored(Soft, string.Join("  ·  ", new[] { c.Name, section?.Name ?? "", role }.Where(x => x.Length > 0)));

        if (!player.Playing)
        {
            if (ImGui.SmallButton(pos > 0 ? "Reprendre" : "Lancer")) player.Start(c);
        }
        else if (ImGui.SmallButton(player.Paused ? "Continuer" : "Pause"))
        {
            player.TogglePause();
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("Stop")) player.Stop();
        ImGui.SameLine();
        if (ImGui.SmallButton("Frise")) this.plugin.OpenMain();
        ImGui.Separator();

        // Les prochains repères. Ceux du prompteur sont à taper soi-même.
        var next = Player.NextCues(c, pos, 6);
        if (next.Count == 0)
        {
            ImGui.TextColored(Soft, "Plus rien à venir.");
            return;
        }

        var wrap = ImGui.GetContentRegionAvail().X;
        for (var i = 0; i < next.Count; i++)
        {
            var n = next[i];
            var wait = n.Time - pos;
            var color = n.Manual ? Gold : MainWindow.KindColor(n.Kind);
            ImGui.TextColored(wait < 3 ? Green : Soft, wait < 0.05 ? "maintenant" : $"dans {wait:0} s");
            ImGui.SameLine(86);
            if (n.Manual)
            {
                if (ImGui.SmallButton($"Copier##p{i}")) ImGui.SetClipboardText(n.Line);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Copie la ligne complète, canal compris : il reste à la coller dans le chat du jeu.");
                ImGui.SameLine();
            }

            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Math.Max(120, wrap - ImGui.GetCursorPosX()));
            ImGui.TextColored(color, n.Manual ? $"À TAPER : {n.Text}" : n.Text);
            ImGui.PopTextWrapPos();
        }
    }

    private static string Clock(double seconds)
    {
        seconds = Math.Max(0, seconds);
        var m = (int)(seconds / 60);
        return $"{m:00}:{(int)(seconds - (m * 60)):00}";
    }
}

/// <summary>Affiche les rappels privés en grand, en haut de l'écran, pendant quelques secondes. Ne capte pas la souris.</summary>
public sealed class EchoOverlay : Window
{
    private const double Seconds = 4.5;
    private string text = "";
    private DateTime until = DateTime.MinValue;
    private float scale = 2.2f;

    public EchoOverlay()
        : base("###EntreChatEcho", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing
                                   | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove)
    {
        this.RespectCloseHotkey = false;
        this.DisableWindowSounds = true;
        this.BgAlpha = 0.55f;
    }

    public void Show(string message) => this.Show(message, 2.2f, Seconds);

    /// <summary>Le top de départ : plus gros qu'un rappel, et plus bref.</summary>
    public void ShowTop(string message) => this.Show(message, 4.5f, 3);

    private void Show(string message, float size, double seconds)
    {
        this.text = message;
        this.scale = size;
        this.until = DateTime.UtcNow.AddSeconds(seconds);
        this.IsOpen = true;
    }

    public override void PreDraw()
    {
        var view = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new Vector2(view.Pos.X + (view.Size.X / 2), view.Pos.Y + (view.Size.Y * (this.scale > 3 ? 0.42f : 0.2f))), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
    }

    public override void Draw()
    {
        if (DateTime.UtcNow >= this.until)
        {
            this.IsOpen = false;
            return;
        }

        ImGui.SetWindowFontScale(this.scale);
        ImGui.TextColored(new Vector4(0.98f, 0.82f, 0.45f, 1f), this.text);
        ImGui.SetWindowFontScale(1f);
    }
}
