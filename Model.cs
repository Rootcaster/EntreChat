using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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
    /// <summary>Emote seulement : personnage à cibler juste avant (nom complet, ou &lt;t&gt;, &lt;f&gt;…). Vide = pas de ciblage.</summary>
    public string Target = "";

    public Cue Clone() => new() { Time = this.Time, Text = this.Text, Lead = this.Lead, Length = this.Length, Target = this.Target };
}

public class Track
{
    public string Name = "";
    public TrackKind Kind;
    /// <summary>Ligne de texte : index dans <see cref="Channels.All"/>. Ligne de macro : 0 = individuelles, 1 = partagées.</summary>
    public int Channel;
    /// <summary>Emote seulement : pas de phrase dans le journal (ajoute « motion »).</summary>
    public bool Silent;
    /// <summary>0 = tout le monde joue cette ligne. Sinon numéro du rôle, à partir de 1, dans <see cref="Choreography.Roles"/>.</summary>
    public int Role;
    /// <summary>Texte seulement : prompteur. Le texte n'est pas envoyé, il s'affiche pour que le joueur le tape lui-même.</summary>
    public bool Manual;
    public List<Cue> Cues = [];
}

/// <summary>Un rôle de la chorégraphie, tenu par un danseur.</summary>
public class Role
{
    /// <summary>Nom libre du rôle : « Danseur 1 », « Narratrice »…</summary>
    public string Name = "";
    /// <summary>Nom du personnage qui tient le rôle. Facultatif : sert à proposer des cibles.</summary>
    public string Character = "";
}

/// <summary>Une section nommée, posée sur la règle : « Refrain », « Final »…</summary>
public class Marker
{
    public float Time;
    public string Name = "";
}

public class Choreography
{
    public string Name = "Nouvelle chorégraphie";
    /// <summary>Durée totale en secondes.</summary>
    public float Duration = 60;
    public List<Track> Tracks = [];
    public List<Role> Roles = [];
    public List<Marker> Markers = [];
    /// <summary>Tempo de la musique, en battements par minute. 0 = pas de métronome.</summary>
    public float Bpm;
    /// <summary>Moment du premier temps, en secondes.</summary>
    public float BeatOffset;
    /// <summary>Rôle tenu par ce joueur : -1 = à choisir, 0 = tous les rôles, sinon numéro du rôle à partir de 1.</summary>
    public int MyRole;

    public const float MaxDuration = 3600;
    public const int MaxRoles = 24;

    /// <summary>Vrai tant que la chorégraphie a des rôles et que le joueur n'a pas choisi le sien.</summary>
    [JsonIgnore]
    public bool NeedsRole => this.Roles.Count > 0 && this.MyRole < 0;

    /// <summary>Durée d'un temps en secondes, ou 0 sans métronome.</summary>
    [JsonIgnore]
    public float Beat => this.Bpm > 0 ? 60f / this.Bpm : 0;

    /// <summary>Vrai si ce joueur joue cette ligne, d'après le rôle qu'il a choisi.</summary>
    public bool IsMine(Track t) => this.Roles.Count == 0 || this.MyRole == 0 || t.Role == 0 || t.Role == this.MyRole;

    public string RoleName(int role) => role >= 1 && role <= this.Roles.Count
        ? (this.Roles[role - 1].Name.Length > 0 ? this.Roles[role - 1].Name : $"Rôle {role}")
        : "Tout le monde";

    /// <summary>Supprime un rôle (index à partir de 0) : ses lignes reviennent à « tout le monde ».</summary>
    public void RemoveRole(int index)
    {
        if (index < 0 || index >= this.Roles.Count) return;
        this.Roles.RemoveAt(index);
        var number = index + 1;
        foreach (var t in this.Tracks)
        {
            if (t.Role == number) t.Role = 0;
            else if (t.Role > number) t.Role--;
        }

        if (this.MyRole == number) this.MyRole = this.Roles.Count > 0 ? -1 : 0;
        else if (this.MyRole > number) this.MyRole--;
        if (this.Roles.Count == 0) this.MyRole = 0;
    }

    /// <summary>Remet toutes les valeurs dans des bornes sûres (config abîmée, code importé).</summary>
    public void Clamp()
    {
        this.Name ??= "";
        this.Duration = float.IsFinite(this.Duration) ? Math.Clamp(this.Duration, 5, MaxDuration) : 60;
        this.Bpm = float.IsFinite(this.Bpm) && this.Bpm >= 20 ? Math.Min(this.Bpm, 400) : 0;
        this.BeatOffset = float.IsFinite(this.BeatOffset) ? Math.Clamp(this.BeatOffset, 0, this.Duration) : 0;
        this.Roles ??= [];
        this.Roles.RemoveAll(r => r == null);
        if (this.Roles.Count > MaxRoles) this.Roles.RemoveRange(MaxRoles, this.Roles.Count - MaxRoles);
        foreach (var r in this.Roles)
        {
            r.Name ??= "";
            r.Character ??= "";
        }

        this.MyRole = this.Roles.Count == 0 ? 0 : Math.Clamp(this.MyRole, -1, this.Roles.Count);
        this.Markers ??= [];
        this.Markers.RemoveAll(m => m == null);
        foreach (var m in this.Markers)
        {
            m.Name ??= "";
            m.Time = float.IsFinite(m.Time) ? Math.Clamp(m.Time, 0, this.Duration) : 0;
        }

        this.Markers.Sort((a, b) => a.Time.CompareTo(b.Time));
        this.Tracks ??= [];
        this.Tracks.RemoveAll(t => t == null);
        foreach (var t in this.Tracks)
        {
            t.Name ??= "";
            t.Kind = (TrackKind)Math.Clamp((int)t.Kind, 0, 3);
            t.Channel = Math.Clamp(t.Channel, 0, Channels.All.Length - 1);
            t.Role = Math.Clamp(t.Role, 0, this.Roles.Count);
            t.Cues ??= [];
            t.Cues.RemoveAll(c => c == null);
            foreach (var c in t.Cues)
            {
                c.Text ??= "";
                c.Target ??= "";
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

/// <summary>Noms de section proposés pour les marqueurs.</summary>
/// <summary>Cible d'un repère : rien (on n'y touche pas), « aucune », une désignation du jeu ou un nom de personnage.</summary>
public static class Targets
{
    /// <summary>Valeur de <see cref="Cue.Target"/> qui demande de désélectionner la cible.</summary>
    public const string None = "<aucune>";

    /// <summary>Sépare « Prénom Nom@Monde » en nom et monde. Le monde est facultatif.</summary>
    public static void Split(string target, out string name, out string world)
    {
        var at = target.IndexOf('@');
        name = string.Join(' ', (at < 0 ? target : target[..at]).Split(' ', System.StringSplitOptions.RemoveEmptyEntries));
        world = at < 0 ? "" : target[(at + 1)..].Trim();
    }
}

public static class Sections
{
    public static readonly string[] Suggested = ["Entrée", "Introduction", "Couplet", "Refrain", "Pont", "Solo", "Final", "Salut"];
}

/// <summary>
/// Partage d'une chorégraphie : le code <c>CHOR1:</c> à copier, le lien qui ouvre l'atelier web,
/// et le fichier <c>.chor</c> (un code par ligne). Même format que l'atelier web.
/// </summary>
public static class ShareCode
{
    public const string Prefix = "CHOR1:";
    public const string AtelierUrl = "https://rootcaster.github.io/EntreChat/atelier.html";
    private const string LinkMark = "#z=";

    /// <summary>La copie partagée ne porte pas le rôle de celui qui l'envoie : chacun choisira le sien.</summary>
    private static string Json(Choreography c)
    {
        var copy = c.Clone();
        copy.MyRole = copy.Roles.Count > 0 ? -1 : 0;
        return JsonConvert.SerializeObject(copy);
    }

    public static string Encode(Choreography c) => Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(Json(c)));

    /// <summary>Lien vers l'atelier web avec la chorégraphie déjà chargée. Elle voyage compressée, après le « # ».</summary>
    public static string EncodeLink(Choreography c)
    {
        using var buffer = new MemoryStream();
        using (var deflate = new DeflateStream(buffer, CompressionLevel.SmallestSize, true))
        {
            var bytes = Encoding.UTF8.GetBytes(Json(c));
            deflate.Write(bytes, 0, bytes.Length);
        }

        var b64 = Convert.ToBase64String(buffer.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return AtelierUrl + LinkMark + b64;
    }

    /// <summary>Contenu d'un fichier .chor : un code par ligne.</summary>
    public static string EncodeFile(IEnumerable<Choreography> list) => string.Join("\n", list.Select(Encode)) + "\n";

    /// <summary>Lit un fichier .chor. Renvoie les chorégraphies lisibles et le nombre de lignes illisibles.</summary>
    public static List<Choreography> DecodeFile(string content, out int errors)
    {
        var result = new List<Choreography>();
        errors = 0;
        foreach (var line in content.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (TryDecode(line, out var c, out _)) result.Add(c);
            else errors++;
        }

        return result;
    }

    /// <summary>Lit un code <c>CHOR1:</c> ou un lien de l'atelier.</summary>
    public static bool TryDecode(string? code, out Choreography result, out string error)
    {
        result = new Choreography();
        error = "";
        code = (code ?? "").Trim();
        var link = code.IndexOf(LinkMark, StringComparison.Ordinal);
        if (link < 0 && !code.StartsWith(Prefix, StringComparison.Ordinal))
        {
            error = "Le presse-papiers ne contient ni code de chorégraphie (CHOR1:…) ni lien de l'atelier.";
            return false;
        }

        if (code.Length > 400_000)
        {
            error = "Code trop long.";
            return false;
        }

        try
        {
            string json;
            if (link >= 0)
            {
                var b64 = code[(link + LinkMark.Length)..].Replace('-', '+').Replace('_', '/');
                b64 = b64.PadRight(b64.Length + ((4 - (b64.Length % 4)) % 4), '=');
                using var input = new MemoryStream(Convert.FromBase64String(b64));
                using var deflate = new DeflateStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                var chunk = new byte[8192];
                int read;
                while ((read = deflate.Read(chunk, 0, chunk.Length)) > 0)
                {
                    output.Write(chunk, 0, read);
                    if (output.Length > 2_000_000) throw new InvalidDataException();
                }

                json = Encoding.UTF8.GetString(output.ToArray());
            }
            else
            {
                json = Encoding.UTF8.GetString(Convert.FromBase64String(code[Prefix.Length..]));
            }

            var c = JsonConvert.DeserializeObject<Choreography>(json);
            if (c == null)
            {
                error = "Code vide.";
                return false;
            }

            c.Clamp();
            if (c.Tracks.Count > 60 || c.Tracks.Sum(t => t.Cues.Count) > 3000 || c.Markers.Count > 200)
            {
                error = "Chorégraphie trop grosse.";
                return false;
            }

            // Celui qui importe choisit son rôle lui-même.
            c.MyRole = c.Roles.Count > 0 ? -1 : 0;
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
        Markers =
        [
            new Marker { Time = 0, Name = "Entrée" },
            new Marker { Time = 25, Name = "Refrain" },
            new Marker { Time = 45, Name = "Final" },
        ],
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

/// <summary>Annuler / rétablir : une pile d'états de la chorégraphie en cours d'édition.</summary>
public sealed class History
{
    private const int Max = 100;
    private readonly List<string> undo = [];
    private readonly List<string> redo = [];
    private Choreography? owner;
    private string current = "";

    public bool CanUndo => this.undo.Count > 0;

    public bool CanRedo => this.redo.Count > 0;

    /// <summary>À appeler quand rien n'est en cours de saisie : note l'état s'il a changé depuis la dernière fois.</summary>
    public void Observe(Choreography c)
    {
        var now = JsonConvert.SerializeObject(c);
        if (!ReferenceEquals(this.owner, c))
        {
            this.owner = c;
            this.undo.Clear();
            this.redo.Clear();
            this.current = now;
            return;
        }

        if (now == this.current) return;
        this.undo.Add(this.current);
        if (this.undo.Count > Max) this.undo.RemoveAt(0);
        this.redo.Clear();
        this.current = now;
    }

    /// <summary>Renvoie l'état précédent, ou null s'il n'y en a pas. L'appelant remplace la chorégraphie par le résultat.</summary>
    public Choreography? Undo(Choreography c) => this.Step(c, this.undo, this.redo);

    public Choreography? Redo(Choreography c) => this.Step(c, this.redo, this.undo);

    private Choreography? Step(Choreography c, List<string> from, List<string> to)
    {
        this.Observe(c);
        if (from.Count == 0) return null;
        to.Add(this.current);
        this.current = from[^1];
        from.RemoveAt(from.Count - 1);
        var restored = JsonConvert.DeserializeObject<Choreography>(this.current)!;
        restored.Clamp();
        this.owner = restored;
        this.current = JsonConvert.SerializeObject(restored);
        return restored;
    }
}
