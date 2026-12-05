using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace EntreChat;

/// <summary>
/// Dessine les marques de placement sur le sol du jeu : des cercles posés dans le monde, projetés à l'écran.
/// Ce ne sont que des repères visuels : rien n'est envoyé et le personnage ne bouge pas tout seul.
/// </summary>
/// <summary>Une marque à montrer : son repère, celui d'où l'on vient (pour le trait), sa couleur, son remplissage et son texte.</summary>
public readonly record struct MarkInfo(Cue Cue, Cue? From, Vector4 Color, float Fill, string Label);

public sealed class GroundOverlay
{
    /// <summary>Rayon d'une marque, en mètres.</summary>
    public const float Radius = 0.45f;
    /// <summary>Sans préavis réglé, la marque suivante apparaît ce nombre de secondes avant son moment.</summary>
    public const float DefaultLead = 5f;
    private const int Segments = 36;
    private const float MaxDistance = 70f;

    private static readonly Vector4 Here = new(0.45f, 0.85f, 0.55f, 1f);
    private static readonly Vector4 Next = new(0.98f, 0.82f, 0.45f, 1f);
    private static readonly Vector4 Plain = new(0.72f, 0.62f, 0.95f, 1f);
    private static readonly Vector4 Faint = new(0.62f, 0.67f, 0.73f, 1f);

    private readonly Plugin plugin;

    public GroundOverlay(Plugin plugin) => this.plugin = plugin;

    /// <summary>Position et direction du personnage du joueur, ou null hors du jeu.</summary>
    public static (Vector3 Position, float Rotation)? Me()
    {
        var me = Plugin.ObjectTable[0];
        return me == null ? null : (me.Position, me.Rotation);
    }

    /// <summary>Vrai si la scène de cette chorégraphie est posée dans la zone où se trouve le joueur.</summary>
    public static bool StageHere(Choreography c) => c.Stage.Set && c.Stage.Territory == Plugin.ClientState.TerritoryType;

    /// <param name="selected">Repère en cours d'édition, mis en valeur.</param>
    /// <param name="editing">Vrai : la frise est ouverte, on montre toutes les marques pour les régler.</param>
    public void Draw(Cue? selected, bool editing)
    {
        var config = this.plugin.Config;
        if (!config.ShowMarks) return;
        var c = config.ActiveChoreography;
        var me = Me();
        if (me == null || !StageHere(c)) return;

        var player = this.plugin.Player;
        var list = ImGui.GetBackgroundDrawList();
        var stage = c.Stage;
        var origin = stage.ToWorld(0, 0, 0);
        if (Vector3.Distance(origin, me.Value.Position) > MaxDistance * 2) return;

        var running = player.Playing && player.CountdownLeft <= 0;
        if (!running && editing) this.DrawStage(list, stage);
        foreach (var mark in Marks(c, player, selected, editing))
        {
            var world = stage.ToWorld(mark.Cue.X, mark.Cue.Y, mark.Cue.Z);
            if (mark.From != null) Line(list, stage.ToWorld(mark.From.X, mark.From.Y, mark.From.Z), world, mark.Color, running ? 0.8f : 0.35f);
            Mark(list, me.Value.Position, world, mark.Color, mark.Fill, mark.Label);
        }
    }

    /// <summary>
    /// Les marques à montrer en ce moment, pour le sol comme pour le plan vu du dessus.
    /// Hors lecture, en réglage : toutes, numérotées. En lecture : pour chaque ligne que je joue, où je dois être et où je vais ensuite.
    /// </summary>
    public static List<MarkInfo> Marks(Choreography c, Player player, Cue? selected, bool editing)
    {
        var marks = new List<MarkInfo>();
        var running = player.Playing && player.CountdownLeft <= 0;
        var pos = player.Position;
        if (!running && editing)
        {
            foreach (var t in c.Tracks.Where(t => t.Kind == TrackKind.Place))
            {
                var mine = c.IsMine(t);
                var sorted = t.Cues.OrderBy(q => q.Time).ToList();
                for (var i = 0; i < sorted.Count; i++)
                {
                    var q = sorted[i];
                    marks.Add(new MarkInfo(q, i > 0 ? sorted[i - 1] : null, q == selected ? Next : mine ? Plain : Faint, q == selected ? 0.35f : 0.15f, $"{i + 1} · {Clock(q.Time)}{Name(c, t, q)}"));
                }
            }

            return marks;
        }

        foreach (var t in c.Tracks.Where(t => t.Kind == TrackKind.Place && c.IsMine(t)))
        {
            var sorted = t.Cues.OrderBy(q => q.Time).ToList();
            if (sorted.Count == 0) continue;
            var current = sorted.LastOrDefault(q => q.Time <= pos + 0.001);
            var next = sorted.FirstOrDefault(q => q.Time > pos + 0.001);

            // Avant le premier placement, sa marque sert de position de départ.
            if (current == null && next != null)
            {
                marks.Add(new MarkInfo(next, null, Next, 0.25f, running ? $"dans {Math.Ceiling(next.Time - pos):0} s{Name(c, t, next)}" : $"départ{Name(c, t, next)}"));
                continue;
            }

            if (current == null) continue;
            marks.Add(new MarkInfo(current, null, Here, 0.18f, Name(c, t, current).TrimStart(' ', '·')));
            if (next == null) continue;
            var lead = next.Lead > 0 ? next.Lead : DefaultLead;
            var left = next.Time - pos;
            if (left > lead) continue;

            // La marque suivante arrive : elle se remplit à mesure que son moment approche.
            marks.Add(new MarkInfo(next, current, Next, 0.15f + (0.45f * (1 - (float)Math.Clamp(left / lead, 0, 1))), $"dans {Math.Ceiling(left):0} s{Name(c, t, next)}"));
        }

        return marks;
    }

    private static string Name(Choreography c, Track t, Cue q)
    {
        var parts = new List<string>();
        if (q.Text.Trim().Length > 0) parts.Add(q.Text.Trim());
        if (c.Roles.Count > 0 && t.Role > 0 && c.MyRole == 0) parts.Add(c.RoleName(t.Role));
        return parts.Count == 0 ? "" : " · " + string.Join(" · ", parts);
    }

    private static string Clock(double seconds) => $"{(int)(seconds / 60)}:{(int)(seconds % 60):00}";

    private static uint Color(Vector4 color, float alpha) => ImGui.GetColorU32(new Vector4(color.X, color.Y, color.Z, alpha));

    /// <summary>La scène : une croix à son origine et une flèche vers l'avant.</summary>
    private void DrawStage(ImDrawListPtr list, Stage stage)
    {
        Line(list, stage.ToWorld(-1.5f, 0, 0), stage.ToWorld(1.5f, 0, 0), Faint, 0.9f);
        Line(list, stage.ToWorld(0, 0, -0.5f), stage.ToWorld(0, 0, 2f), Faint, 0.9f);
        Line(list, stage.ToWorld(0, 0, 2f), stage.ToWorld(-0.3f, 0, 1.6f), Faint, 0.9f);
        Line(list, stage.ToWorld(0, 0, 2f), stage.ToWorld(0.3f, 0, 1.6f), Faint, 0.9f);
        if (Plugin.GameGui.WorldToScreen(stage.ToWorld(0, 0, 2.2f), out var at)) Text(list, at, "public", Faint);
        if (Plugin.GameGui.WorldToScreen(stage.ToWorld(0, 0, 0), out var o)) Text(list, o + new Vector2(0, 14), "scène", Faint);
    }

    private static void Line(ImDrawListPtr list, Vector3 from, Vector3 to, Vector4 color, float alpha)
    {
        if (!Plugin.GameGui.WorldToScreen(from, out var a) || !Plugin.GameGui.WorldToScreen(to, out var b)) return;
        list.AddLine(a, b, Color(color, alpha), 2f);
    }

    /// <summary>Un cercle posé à plat sur le sol, avec son texte au-dessus.</summary>
    private static void Mark(ImDrawListPtr list, Vector3 me, Vector3 world, Vector4 color, float fill, string label)
    {
        if (Vector3.Distance(me, world) > MaxDistance) return;
        var points = new Vector2[Segments];
        for (var i = 0; i < Segments; i++)
        {
            var a = i * MathF.Tau / Segments;
            // Un point hors de l'écran fausserait le tracé : on renonce à cette marque pour cette image.
            if (!Plugin.GameGui.WorldToScreen(world + new Vector3(MathF.Cos(a) * Radius, 0, MathF.Sin(a) * Radius), out points[i])) return;
        }

        foreach (var p in points) list.PathLineTo(p);
        list.PathFillConvex(Color(color, fill));
        foreach (var p in points) list.PathLineTo(p);
        list.PathStroke(Color(color, 0.95f), ImDrawFlags.Closed, 3f);
        if (label.Length > 0 && Plugin.GameGui.WorldToScreen(world + new Vector3(0, 0.25f, 0), out var at)) Text(list, at - new Vector2(0, 26), label, color);
    }

    /// <summary>Texte centré, avec une ombre pour rester lisible sur n'importe quel sol.</summary>
    private static void Text(ImDrawListPtr list, Vector2 at, string text, Vector4 color)
    {
        var size = ImGui.CalcTextSize(text);
        var p = at - new Vector2(size.X / 2, size.Y / 2);
        list.AddText(p + new Vector2(1, 1), Color(new Vector4(0, 0, 0, 1), 0.9f), text);
        list.AddText(p, Color(color, 1f), text);
    }
}
