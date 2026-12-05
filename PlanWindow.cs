using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace EntreChat;

/// <summary>
/// Plan de scène : la scène vue du dessus, le public en haut. On y voit les marques de placement,
/// son personnage et les membres du groupe. Hors lecture, une marque se déplace en la glissant.
/// </summary>
public sealed class PlanWindow : Window
{
    private static readonly Vector4 Soft = new(0.62f, 0.67f, 0.73f, 1f);
    private static readonly Vector4 Gold = new(0.90f, 0.72f, 0.35f, 1f);
    private static readonly Vector4 MeColor = new(1f, 1f, 1f, 1f);
    private static readonly Vector4 PartyColor = new(0.36f, 0.62f, 0.90f, 1f);

    private readonly Plugin plugin;
    private float scale = 28f;
    private Vector2 pan;
    private Cue? dragged;
    private bool follow;

    public PlanWindow(Plugin plugin)
        : base("EntreChat · plan de scène###EntreChatPlan", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        this.plugin = plugin;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(320, 320),
            MaximumSize = new Vector2(1400, 1400),
        };
        this.Size = new Vector2(480, 520);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var c = this.plugin.Config.ActiveChoreography;
        var player = this.plugin.Player;
        var me = GroundOverlay.Me();
        if (!c.Stage.Set)
        {
            ImGui.TextColored(Gold, "Pas encore de scène pour cette chorégraphie.");
            ImGui.TextWrapped("Place-toi au centre de la scène, face au public, puis clique sur « Poser la scène ici » dans l'onglet « Scène » de la frise.");
            return;
        }

        var here = GroundOverlay.StageHere(c);
        ImGui.SetNextItemWidth(130);
        ImGui.SliderFloat("##zoomplan", ref this.scale, 6, 90, "%.0f px par mètre");
        ImGui.SameLine();
        if (ImGui.Button("Recentrer")) this.pan = Vector2.Zero;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remet le centre de la scène au milieu du plan.\nMolette : zoom. Clic droit glissé : déplacer le plan.");
        ImGui.SameLine();
        ImGui.Checkbox("Me suivre", ref this.follow);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Garde ton personnage au milieu du plan.");
        ImGui.SameLine();
        if (ImGui.Checkbox("Marques en jeu", ref this.plugin.Config.ShowMarks)) this.plugin.Config.Save();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Coché : les marques sont aussi dessinées sur le sol du jeu.\nDécoché : rien n'est dessiné en jeu, tout se lit sur ce plan.");
        if (!here) ImGui.TextColored(Gold, "La scène a été posée dans une autre zone : les personnages ne sont pas montrés.");

        var size = ImGui.GetContentRegionAvail();
        if (size.X < 50 || size.Y < 50) return;
        var origin = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("plan", size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
        var hovered = ImGui.IsItemHovered();
        var io = ImGui.GetIO();
        if (hovered && io.MouseWheel != 0) this.scale = Math.Clamp(this.scale * (io.MouseWheel > 0 ? 1.15f : 1 / 1.15f), 6, 90);
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Right)) { this.pan += io.MouseDelta; this.follow = false; }

        var stage = c.Stage;
        (float Right, float Up, float Forward)? mine = here && me != null ? stage.ToStage(me.Value.Position) : null;
        if (this.follow && mine != null) this.pan = new Vector2(-mine.Value.Right * this.scale, mine.Value.Forward * this.scale);
        var center = origin + (size / 2) + this.pan;

        // Le public est en haut : « vers l'avant » monte, « à droite » va à droite.
        Vector2 At(float right, float forward) => center + new Vector2(right * this.scale, -forward * this.scale);

        var list = ImGui.GetWindowDrawList();
        list.PushClipRect(origin, origin + size, true);
        list.AddRectFilled(origin, origin + size, Color(new Vector4(0, 0, 0, 1), 0.35f));

        // Quadrillage : un trait par mètre, plus marqué tous les cinq mètres.
        var step = this.scale >= 14 ? 1 : 5;
        var left = (int)Math.Floor((origin.X - center.X) / this.scale / step) * step;
        var right = (int)Math.Ceiling((origin.X + size.X - center.X) / this.scale / step) * step;
        for (var x = left; x <= right; x += step)
            list.AddLine(new Vector2(center.X + (x * this.scale), origin.Y), new Vector2(center.X + (x * this.scale), origin.Y + size.Y), Color(Soft, x % 5 == 0 ? 0.22f : 0.08f));
        var top = (int)Math.Floor((origin.Y - center.Y) / this.scale / step) * step;
        var bottom = (int)Math.Ceiling((origin.Y + size.Y - center.Y) / this.scale / step) * step;
        for (var y = top; y <= bottom; y += step)
            list.AddLine(new Vector2(origin.X, center.Y + (y * this.scale)), new Vector2(origin.X + size.X, center.Y + (y * this.scale)), Color(Soft, y % 5 == 0 ? 0.22f : 0.08f));

        // La scène : une croix à son centre et une flèche vers le public.
        list.AddLine(At(-1.5f, 0), At(1.5f, 0), Color(Soft, 0.9f), 2f);
        list.AddLine(At(0, -0.5f), At(0, 2f), Color(Soft, 0.9f), 2f);
        list.AddLine(At(0, 2f), At(-0.3f, 1.6f), Color(Soft, 0.9f), 2f);
        list.AddLine(At(0, 2f), At(0.3f, 1.6f), Color(Soft, 0.9f), 2f);
        Label(list, new Vector2(origin.X + (size.X / 2), origin.Y + 12), "PUBLIC", Soft);
        Label(list, new Vector2(origin.X + (size.X / 2), origin.Y + size.Y - 12), "fond de scène", Soft);

        // Les marques : les mêmes qu'au sol. Hors lecture, toutes sont montrées et se déplacent à la souris.
        var running = player.Playing && player.CountdownLeft <= 0;
        var marks = GroundOverlay.Marks(c, player, this.plugin.Main.SelectedCue, true);
        var radius = Math.Max(5f, GroundOverlay.Radius * this.scale);
        Cue? under = null;
        foreach (var mark in marks)
        {
            var p = At(mark.Cue.X, mark.Cue.Z);
            if (mark.From != null) list.AddLine(At(mark.From.X, mark.From.Z), p, Color(mark.Color, running ? 0.8f : 0.35f), 2f);
            list.AddCircleFilled(p, radius, Color(mark.Color, mark.Fill + 0.1f));
            list.AddCircle(p, radius, Color(mark.Color, 0.95f), 0, 2f);
            Label(list, p - new Vector2(0, radius + 9), mark.Label, mark.Color);
            if (hovered && Vector2.Distance(io.MousePos, p) <= radius + 4) under = mark.Cue;
        }

        if (!running)
        {
            if (under != null && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                this.dragged = under;
                this.plugin.Main.SelectCue(under);
            }

            if (this.dragged != null && ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                // Par pas de 10 cm ; Maj : placement libre.
                var x = (io.MousePos.X - center.X) / this.scale;
                var z = -(io.MousePos.Y - center.Y) / this.scale;
                this.dragged.X = io.KeyShift ? x : MathF.Round(x * 10) / 10;
                this.dragged.Z = io.KeyShift ? z : MathF.Round(z * 10) / 10;
            }
            else
            {
                this.dragged = null;
            }

            if (under != null && this.dragged == null) ImGui.SetTooltip("Glisse pour déplacer cette marque. Maj : placement libre.");
        }

        // Les personnages : le groupe d'abord, soi par-dessus.
        if (here)
        {
            foreach (var (name, position) in Party(me?.Position))
            {
                var (r, _, f) = stage.ToStage(position);
                var p = At(r, f);
                list.AddCircleFilled(p, 5f, Color(PartyColor, 0.95f));
                Label(list, p + new Vector2(0, 14), name, PartyColor);
            }

            if (me != null && mine != null)
            {
                var p = At(mine.Value.Right, mine.Value.Forward);

                // Un triangle tourné comme le personnage.
                var ahead = stage.ToStage(me.Value.Position + new Vector3(MathF.Sin(me.Value.Rotation), 0, MathF.Cos(me.Value.Rotation)));
                var dir = Vector2.Normalize(new Vector2(ahead.Right - mine.Value.Right, -(ahead.Forward - mine.Value.Forward)));
                if (float.IsNaN(dir.X)) dir = new Vector2(0, -1);
                var side = new Vector2(-dir.Y, dir.X);
                list.AddTriangleFilled(p + (dir * 10), p - (dir * 6) + (side * 6), p - (dir * 6) - (side * 6), Color(MeColor, 1f));
                Label(list, p + new Vector2(0, 16), "toi", MeColor);
            }
        }

        list.PopClipRect();
    }

    /// <summary>Les membres du groupe présents dans la zone, sauf soi.</summary>
    private static IEnumerable<(string Name, Vector3 Position)> Party(Vector3? me)
    {
        var mine = Plugin.ObjectTable[0]?.EntityId ?? 0;
        foreach (var member in Plugin.PartyList)
        {
            var obj = member.GameObject;
            if (obj == null || obj.EntityId == mine) continue;
            yield return (member.Name.TextValue, obj.Position);
        }
    }

    private static uint Color(Vector4 color, float alpha) => ImGui.GetColorU32(new Vector4(color.X, color.Y, color.Z, alpha));

    private static void Label(ImDrawListPtr list, Vector2 at, string text, Vector4 color)
    {
        if (text.Length == 0) return;
        var size = ImGui.CalcTextSize(text);
        var p = at - (size / 2);
        list.AddText(p + new Vector2(1, 1), Color(new Vector4(0, 0, 0, 1), 0.9f), text);
        list.AddText(p, Color(color, 1f), text);
    }
}
