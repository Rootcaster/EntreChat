using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace EntreChat;

/// <summary>Rôle d'une ligne de la frise.</summary>
public enum TrackKind
{
    /// <summary>Texte envoyé dans un canal du jeu.</summary>
    Text = 0,
    /// <summary>Emote officielle du jeu (/dance, /bow…).</summary>
    Emote = 1,
    /// <summary>Rappel privé, visible seulement par soi.</summary>
    Echo = 2,
    /// <summary>Macro du joueur (individuelle ou partagée), lancée par son numéro.</summary>
    Macro = 3,
}

/// <summary>Un repère posé sur une ligne.</summary>
public class Cue
{
    /// <summary>Moment du repère, en secondes depuis le début.</summary>
    public float Time;
    /// <summary>Texte à dire, commande d'emote, rappel ou numéro de macro (0 à 99), selon la ligne.</summary>
    public string Text = "";
    /// <summary>Écho seulement : secondes d'avance du préavis (« Dans 15 s : … »). 0 = pas de préavis.</summary>
    public float Lead;
    /// <summary>Durée affichée sur la frise, en secondes. N'a aucun effet en jeu.</summary>
    public float Length;
}

public class Track
{
    public string Name = "";
    public TrackKind Kind;
    /// <summary>Ligne de texte : index dans <see cref="Channels.All"/>. Ligne de macro : 0 = individuelles, 1 = partagées.</summary>
    public int Channel;
    /// <summary>Emote seulement : pas de phrase dans le journal (ajoute « motion »).</summary>
    public bool Silent;
    public List<Cue> Cues = [];
}

public class Choreography
{
    public string Name = "Nouvelle chorégraphie";
    /// <summary>Durée totale en secondes.</summary>
    public float Duration = 60;
    public List<Track> Tracks = [];

    public const float MaxDuration = 3600;

    /// <summary>Remet toutes les valeurs dans des bornes sûres (config abîmée, code importé).</summary>
    public void Clamp()
    {
        this.Name ??= "";
        this.Duration = float.IsFinite(this.Duration) ? Math.Clamp(this.Duration, 5, MaxDuration) : 60;
        this.Tracks ??= [];
        this.Tracks.RemoveAll(t => t == null);
        foreach (var t in this.Tracks)
        {
            t.Name ??= "";
            t.Kind = (TrackKind)Math.Clamp((int)t.Kind, 0, 3);
            t.Channel = Math.Clamp(t.Channel, 0, Channels.All.Length - 1);
            t.Cues ??= [];
            t.Cues.RemoveAll(c => c == null);
            foreach (var c in t.Cues)
            {
                c.Text ??= "";
                c.Time = float.IsFinite(c.Time) ? Math.Clamp(c.Time, 0, this.Duration) : 0;
                c.Lead = float.IsFinite(c.Lead) ? Math.Clamp(c.Lead, 0, 600) : 0;
                c.Length = float.IsFinite(c.Length) ? Math.Clamp(c.Length, 0, this.Duration) : 0;
            }
        }
    }

    public Choreography Clone() => JsonConvert.DeserializeObject<Choreography>(JsonConvert.SerializeObject(this))!;
}

public static class Channels
{
    /// <summary>Préfixe vide : le texte du repère est envoyé tel quel et doit commencer par « / ».</summary>
    public static readonly (string Label, string Prefix)[] All =
    [
        ("Dire", "/s"),
        ("Émote libre (/em)", "/em"),
        ("Crier", "/y"),
        ("Hurler", "/sh"),
        ("Groupe", "/p"),
        ("Alliance", "/a"),
        ("Compagnie libre", "/fc"),
        ("Commande libre", ""),
    ];
}

/// <summary>Limite du jeu : un message de chat, commande du canal comprise, tient en 500 octets.</summary>
public static class ChatLimits
{
    public const int MaxBytes = 500;

    /// <summary>Taille d'une ligne telle que le jeu la compte : en octets UTF-8 (une lettre accentuée en vaut 2).</summary>
    public static int Bytes(string line) => Encoding.UTF8.GetByteCount(line);
}

/// <summary>Macros du joueur : deux jeux de 100, numérotés de 0 à 99 comme dans le jeu.</summary>
public static class Macros
{
    public const int Count = 100;
    public static readonly string[] Sets = ["Individuelles", "Partagées"];

    public static int SetOf(Track t) => t.Channel == 1 ? 1 : 0;

    public static bool TryNumber(string? text, out int number) =>
        int.TryParse((text ?? "").Trim(), out number) && number is >= 0 and < Count;

    public static string Label(int set, int number) => $"Macro {(set == 1 ? "partagée" : "individuelle")} n° {number}";
}

/// <summary>Code à copier pour partager une chorégraphie. Même format que la page d'aperçu.</summary>
public static class ShareCode
{
    public const string Prefix = "CHOR1:";

    public static string Encode(Choreography c) =>
        Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(c)));

    public static bool TryDecode(string? code, out Choreography result, out string error)
    {
        result = new Choreography();
        error = "";
        code = (code ?? "").Trim();
        if (!code.StartsWith(Prefix, StringComparison.Ordinal))
        {
            error = "Le presse-papiers ne contient pas de code de chorégraphie (il commence par CHOR1:).";
            return false;
        }

        if (code.Length > 400_000)
        {
            error = "Code trop long.";
            return false;
        }

        try
        {
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(code[Prefix.Length..]));
            var c = JsonConvert.DeserializeObject<Choreography>(json);
            if (c == null)
            {
                error = "Code vide.";
                return false;
            }

            c.Clamp();
            if (c.Tracks.Count > 40 || c.Tracks.Sum(t => t.Cues.Count) > 2000)
            {
                error = "Chorégraphie trop grosse.";
                return false;
            }

            result = c;
            return true;
        }
        catch (Exception)
        {
            error = "Code illisible : il est peut-être coupé.";
            return false;
        }
    }
}

public static class Samples
{
    public static Choreography Create() => new()
    {
        Name = "[Exemple] Entrée en scène",
        Duration = 60,
        Tracks =
        [
            new Track
            {
                Name = "Paroles", Kind = TrackKind.Text, Channel = 0,
                Cues =
                [
                    new Cue { Time = 2, Text = "Mesdames et messieurs, bonsoir !" },
                    new Cue { Time = 52, Text = "Merci à tous !" },
                ],
            },
            new Track
            {
                Name = "Danse", Kind = TrackKind.Emote,
                Cues =
                [
                    new Cue { Time = 0, Text = "/bow", Length = 3 },
                    new Cue { Time = 8, Text = "/dance", Length = 12 },
                    new Cue { Time = 25, Text = "/stepdance", Length = 15 },
                    new Cue { Time = 45, Text = "/harvestdance", Length = 8 },
                    new Cue { Time = 55, Text = "/bow", Length = 3 },
                ],
            },
            new Track
            {
                Name = "Placements", Kind = TrackKind.Echo,
                Cues =
                [
                    new Cue { Time = 25, Text = "Déplace-toi vers la droite", Lead = 15 },
                    new Cue { Time = 45, Text = "Reviens au centre", Lead = 5 },
                ],
            },
        ],
    };
}
