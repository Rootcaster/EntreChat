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
    /// <summary>Marque au sol : où se tenir à ce moment. Rien n'est envoyé, rien ne bouge tout seul.</summary>
    Place = 4,
    /// <summary>Change l'état d'un mod Penumbra du joueur : une case ou un choix d'un de ses groupes d'options.</summary>
    Mod = 5,
}

/// <summary>
/// La scène : un point et une direction dans le monde. Les placements sont mesurés à partir d'elle,
/// si bien que déplacer la scène déplace toutes les marques d'un coup.
/// </summary>
public class Stage
{
    /// <summary>Vrai : la scène a été posée.</summary>
    public bool Set;
    /// <summary>Zone du jeu où elle a été posée. Les marques ne s'affichent que là.</summary>
    public uint Territory;
    public float X;
    public float Y;
    public float Z;
    /// <summary>Direction du fond de scène vers le public, en radians (celle du personnage au moment de la pose).</summary>
    public float Rotation;

    /// <summary>Position dans le monde d'un point de la scène : « right » mètres à droite, « forward » mètres vers l'avant.</summary>
    public System.Numerics.Vector3 ToWorld(float right, float up, float forward)
    {
        var (sin, cos) = MathF.SinCos(this.Rotation);
        return new System.Numerics.Vector3(this.X + (right * -cos) + (forward * sin), this.Y + up, this.Z + (right * sin) + (forward * cos));
    }

    /// <summary>L'inverse : où se trouve ce point du monde, mesuré depuis la scène.</summary>
    public (float Right, float Up, float Forward) ToStage(System.Numerics.Vector3 world)
    {
        var (sin, cos) = MathF.SinCos(this.Rotation);
        var dx = world.X - this.X;
        var dz = world.Z - this.Z;
        return ((dx * -cos) + (dz * sin), world.Y - this.Y, (dx * sin) + (dz * cos));
    }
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
    /// <summary>Placement seulement : position mesurée depuis la scène, en mètres. X = vers la droite, Z = vers l'avant, Y = hauteur.</summary>
    public float X;
    public float Y;
    public float Z;
    /// <summary>Mod seulement (le dossier du mod est dans <see cref="Text"/>) : son nom, pour le retrouver si le dossier diffère d'un joueur à l'autre.</summary>
    public string ModName = "";
    /// <summary>Mod seulement : le groupe d'options à régler.</summary>
    public string Group = "";
    /// <summary>Mod seulement : les choix voulus dans ce groupe. Un seul pour un menu déroulant, zéro ou plusieurs pour des cases.</summary>
    public List<string> Options = [];
    /// <summary>Mod seulement : ce qui est redessiné après le changement. 0 = le personnage, 1 = la mascotte seule, 2 = les deux, 3 = rien.</summary>
    public int Redraw;

    public Cue Clone() => new()
    {
        Time = this.Time, Text = this.Text, Lead = this.Lead, Length = this.Length, Target = this.Target, X = this.X, Y = this.Y, Z = this.Z,
        ModName = this.ModName, Group = this.Group, Options = this.Options.ToList(), Redraw = this.Redraw,
    };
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
    /// <summary>Dossier de la bibliothèque où elle est rangée (un album, un spectacle…). Vide : sans dossier.</summary>
    public string Folder = "";
    /// <summary>Durée totale en secondes.</summary>
    public float Duration = 60;
    /// <summary>La scène d'où sont mesurés les placements.</summary>
    public Stage Stage = new();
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
        this.Folder = Library.Clean(this.Folder);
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
        this.Stage ??= new Stage();
        this.Tracks ??= [];
        this.Tracks.RemoveAll(t => t == null);
        foreach (var t in this.Tracks)
        {
            t.Name ??= "";
            t.Kind = (TrackKind)Math.Clamp((int)t.Kind, 0, 5);
            t.Channel = Math.Clamp(t.Channel, 0, Channels.All.Length - 1);
            t.Role = Math.Clamp(t.Role, 0, this.Roles.Count);
            t.Cues ??= [];
            t.Cues.RemoveAll(c => c == null);
            foreach (var c in t.Cues)
            {
                c.Text ??= "";
                c.Target ??= "";
                c.ModName ??= "";
                c.Group ??= "";
                c.Options ??= [];
                c.Options.RemoveAll(o => o == null);
                c.Redraw = Math.Clamp(c.Redraw, 0, 3);
                c.Time = float.IsFinite(c.Time) ? Math.Clamp(c.Time, 0, this.Duration) : 0;
                c.Lead = float.IsFinite(c.Lead) ? Math.Clamp(c.Lead, 0, 600) : 0;
                c.Length = float.IsFinite(c.Length) ? Math.Clamp(c.Length, 0, this.Duration) : 0;
                c.X = float.IsFinite(c.X) ? Math.Clamp(c.X, -200, 200) : 0;
                c.Y = float.IsFinite(c.Y) ? Math.Clamp(c.Y, -50, 50) : 0;
                c.Z = float.IsFinite(c.Z) ? Math.Clamp(c.Z, -200, 200) : 0;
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
/// <summary>Bibliothèque : les chorégraphies sont rangées dans des dossiers, dans l'ordre choisi par le joueur.</summary>
public static class Library
{
    public const int MaxName = 40;

    /// <summary>Nom de dossier propre : espaces réduits, longueur limitée. Vide = sans dossier.</summary>
    public static string Clean(string? name)
    {
        var s = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length > MaxName ? s[..MaxName].Trim() : s;
    }

    public static string Label(string folder) => folder.Length == 0 ? "Sans dossier" : folder;

    /// <summary>Met la liste des dossiers d'accord avec les chorégraphies : un dossier utilisé existe toujours.</summary>
    public static void Sync(Configuration config)
    {
        config.Folders ??= [];
        var clean = config.Folders.Select(Clean).Where(f => f.Length > 0).Distinct().ToList();
        foreach (var c in config.Choreographies)
        {
            c.Folder = Clean(c.Folder);
            if (c.Folder.Length > 0 && !clean.Contains(c.Folder)) clean.Add(c.Folder);
        }

        if (clean.SequenceEqual(config.Folders)) return;
        config.Folders.Clear();
        config.Folders.AddRange(clean);
    }

    /// <summary>Applique un changement d'ordre sans perdre la chorégraphie ouverte.</summary>
    public static void Keep(Configuration config, Action change)
    {
        var active = config.ActiveChoreography;
        change();
        config.Active = Math.Max(0, config.Choreographies.IndexOf(active));
    }

    /// <summary>Range une chorégraphie dans un dossier : devant <paramref name="before"/>, sinon à la fin du dossier.</summary>
    public static void MoveTo(Configuration config, Choreography c, string folder, Choreography? before = null)
    {
        var list = config.Choreographies;
        if (!list.Contains(c)) return;
        Keep(config, () =>
        {
            list.Remove(c);
            c.Folder = Clean(folder);
            var at = before != null ? list.IndexOf(before) : list.FindLastIndex(x => x.Folder == c.Folder) + 1;
            list.Insert(at <= 0 && before == null ? list.Count : Math.Max(0, at), c);
        });
        Sync(config);
    }

    /// <summary>Monte ou descend une chorégraphie d'un cran dans son dossier.</summary>
    public static void Step(Configuration config, Choreography c, int delta)
    {
        var other = Neighbour(config, c, delta);
        if (other == null) return;
        var list = config.Choreographies;
        Keep(config, () =>
        {
            var a = list.IndexOf(c);
            var b = list.IndexOf(other);
            (list[a], list[b]) = (list[b], list[a]);
        });
    }

    /// <summary>La chorégraphie précédente ou suivante du même dossier, ou null au bout.</summary>
    public static Choreography? Neighbour(Configuration config, Choreography c, int delta)
    {
        var same = config.Choreographies.Where(x => x.Folder == c.Folder).ToList();
        var i = same.IndexOf(c) + delta;
        return i >= 0 && i < same.Count && same.Contains(c) ? same[i] : null;
    }

    /// <summary>Numéro d'une chorégraphie dans son dossier, à partir de 1. C'est son numéro de chanson dans le concert.</summary>
    public static int NumberOf(Configuration config, Choreography c) =>
        config.Choreographies.Where(x => x.Folder == c.Folder).ToList().IndexOf(c) + 1;

    /// <summary>La chanson numéro <paramref name="number"/> d'un dossier, ou null.</summary>
    public static Choreography? Song(Configuration config, string folder, int number) =>
        number < 1 ? null : config.Choreographies.Where(x => x.Folder == folder).Skip(number - 1).FirstOrDefault();

    /// <summary>Empreinte courte d'un texte (FNV-1a, 4 caractères). L'atelier web calcule la même.</summary>
    public static string Hash(string text)
    {
        var h = 2166136261u;
        foreach (var ch in text)
        {
            h ^= ch;
            h *= 16777619u;
        }

        const string digits = "0123456789abcdefghijklmnopqrstuvwxyz";
        var n = h % 1679616u;
        var result = new char[4];
        for (var i = 3; i >= 0; i--)
        {
            result[i] = digits[(int)(n % 36)];
            n /= 36;
        }

        return new string(result);
    }

    /// <summary>
    /// Empreinte de ce qu'une chorégraphie joue : nom, durée, rôles, lignes et repères.
    /// Deux joueurs qui ont la même empreinte joueront la même chose. Le rôle choisi par chacun n'en fait pas partie.
    /// </summary>
    public static string Fingerprint(Choreography c)
    {
        static long Ms(double seconds) => (long)Math.Round(seconds * 1000);
        var sb = new StringBuilder();
        sb.Append(c.Name).Append('\n').Append(Ms(c.Duration)).Append('\n');
        foreach (var r in c.Roles) sb.Append(r.Name).Append('\n');
        foreach (var t in c.Tracks)
        {
            sb.Append((int)t.Kind).Append(',').Append(t.Channel).Append(',').Append(t.Silent ? 1 : 0).Append(',').Append(t.Role).Append(',').Append(t.Manual ? 1 : 0).Append('\n');
            foreach (var q in t.Cues)
            {
                sb.Append(Ms(q.Time)).Append('|').Append(q.Text).Append('|').Append(Ms(q.Lead)).Append('|').Append(q.Target);

                // Les positions comptent, au centimètre, mais seulement sur les lignes de placement : les autres gardent leur empreinte.
                if (t.Kind == TrackKind.Place) sb.Append('|').Append(Ms(q.X) / 10).Append('|').Append(Ms(q.Y) / 10).Append('|').Append(Ms(q.Z) / 10);
                if (t.Kind == TrackKind.Mod) sb.Append('|').Append(q.ModName).Append('|').Append(q.Group).Append('|').Append(string.Join(',', q.Options)).Append('|').Append(q.Redraw);
                sb.Append('\n');
            }
        }

        return Hash(sb.ToString());
    }

    /// <summary>Les empreintes des chansons d'un concert, dans l'ordre.</summary>
    public static List<string> Fingerprints(Configuration config, string folder) =>
        config.Choreographies.Where(x => x.Folder == folder).Select(Fingerprint).ToList();

    /// <summary>Trie un dossier par nom, sans toucher à la place des autres.</summary>
    public static void SortFolder(Configuration config, string folder)
    {
        var list = config.Choreographies;
        Keep(config, () =>
        {
            var slots = Enumerable.Range(0, list.Count).Where(i => list[i].Folder == folder).ToList();
            var sorted = slots.Select(i => list[i]).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            for (var k = 0; k < slots.Count; k++) list[slots[k]] = sorted[k];
        });
    }

    /// <summary>Renomme un dossier. Si le nouveau nom existe déjà, les deux dossiers sont réunis.</summary>
    public static void RenameFolder(Configuration config, string folder, string name)
    {
        name = Clean(name);
        if (name.Length == 0 || name == folder) return;
        foreach (var c in config.Choreographies.Where(c => c.Folder == folder)) c.Folder = name;
        if (config.ListenConcert == folder) config.ListenConcert = name;
        var i = config.Folders.IndexOf(folder);
        if (i >= 0 && !config.Folders.Contains(name)) config.Folders[i] = name;
        else config.Folders.Remove(folder);
        Sync(config);
    }

    /// <summary>Supprime un dossier : son contenu retourne « sans dossier ».</summary>
    public static void DeleteFolder(Configuration config, string folder)
    {
        foreach (var c in config.Choreographies.Where(c => c.Folder == folder)) c.Folder = "";
        if (config.ListenConcert == folder) config.ListenConcert = "";
        config.Folders.Remove(folder);
    }

    public static void StepFolder(Configuration config, string folder, int delta)
    {
        var a = config.Folders.IndexOf(folder);
        var b = a + delta;
        if (a < 0 || b < 0 || b >= config.Folders.Count) return;
        (config.Folders[a], config.Folders[b]) = (config.Folders[b], config.Folders[a]);
    }
}

public enum SignalKind
{
    None,
    /// <summary>Lancer une chanson du concert.</summary>
    Start,
    Pause,
    /// <summary>Relancer après une pause.</summary>
    Resume,
    Stop,
    /// <summary>Vérifier que tout le groupe a le même concert.</summary>
    Check,
}

/// <summary>
/// Signal de concert : un message du chat qui commande tout le groupe à la fois.
/// Il s'écrit « ~Nom du concert » suivi du numéro de la chanson, ou de « pause », « go », « stop ».
/// Le nom du concert est celui du dossier : c'est le meneur qui le choisit, et tout le monde l'a en important le dossier.
/// </summary>
public static class Signal
{
    public const string Mark = "~";

    public static string Start(string concert, int number, double pos = 0)
    {
        var at = (int)Math.Floor(Math.Max(0, pos));
        return $"{Mark}{concert} {number}" + (at > 0 ? $" {at / 60}:{at % 60:00}" : "");
    }

    public static string Pause(string concert) => $"{Mark}{concert} pause";

    public static string Resume(string concert) => $"{Mark}{concert} go";

    public static string Stop(string concert) => $"{Mark}{concert} stop";

    /// <summary>
    /// Signal de vérification : une empreinte par chanson, dans l'ordre du concert.
    /// Si la liste ne tient pas dans un message du jeu, une seule empreinte pour tout le concert.
    /// </summary>
    public static string Check(string concert, IReadOnlyList<string> prints)
    {
        var full = $"{Mark}{concert} verif {string.Join(' ', prints)}";
        return ChatLimits.Bytes(full) <= ChatLimits.MaxBytes - 20 ? full : $"{Mark}{concert} verif ={prints.Count}:{Library.Hash(string.Join(' ', prints))}";
    }

    /// <summary>
    /// Compare les empreintes reçues du meneur avec celles de son propre concert.
    /// Renvoie la phrase de réponse, à dire au groupe.
    /// </summary>
    public static string Compare(string concert, string[] theirs, IReadOnlyList<string> mine, IReadOnlyList<int> noRole, out bool ok)
    {
        var problems = new List<string>();
        if (theirs.Length == 1 && theirs[0].StartsWith('='))
        {
            if (theirs[0] != $"={mine.Count}:{Library.Hash(string.Join(' ', mine))}") problems.Add($"mon concert est différent ({mine.Count} chansons chez moi)");
        }
        else
        {
            var different = Enumerable.Range(0, Math.Min(theirs.Length, mine.Count)).Where(i => theirs[i] != mine[i]).Select(i => i + 1).ToList();
            if (different.Count > 0) problems.Add($"chansons différentes : {string.Join(", ", different)}");
            if (mine.Count < theirs.Length) problems.Add(mine.Count == 0 ? "je n'ai pas ce concert" : theirs.Length - mine.Count == 1 ? $"il me manque la chanson {theirs.Length}" : $"il me manque les chansons {mine.Count + 1} à {theirs.Length}");
            if (mine.Count > theirs.Length) problems.Add($"j'ai {mine.Count - theirs.Length} chanson(s) en trop");
        }

        if (noRole.Count > 0) problems.Add($"rôle à choisir : {string.Join(", ", noRole)}");
        ok = problems.Count == 0;
        return ok ? $"[EntreChat] {concert} : OK, {mine.Count} chanson(s)." : $"[EntreChat] {concert} : PAS OK, {string.Join(" ; ", problems)}.";
    }

    /// <summary>Cherche dans un message du chat un signal adressé à ce concert.</summary>
    public static SignalKind Parse(string text, string concert, out int number, out double pos, out string[] prints)
    {
        number = 0;
        pos = 0;
        prints = [];
        if (concert.Length == 0) return SignalKind.None;
        var head = Mark + concert;
        var at = text.IndexOf(head, StringComparison.CurrentCultureIgnoreCase);
        if (at < 0) return SignalKind.None;
        var rest = text[(at + head.Length)..];

        // « ~Gala » ne doit pas répondre à « ~Galaxie 2 ».
        if (rest.Length == 0 || !char.IsWhiteSpace(rest[0])) return SignalKind.None;
        var words = rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return SignalKind.None;
        switch (words[0].ToLowerInvariant())
        {
            case "pause": return SignalKind.Pause;
            case "go": return SignalKind.Resume;
            case "stop": return SignalKind.Stop;
            case "verif":
                prints = words[1..];
                return prints.Length > 0 ? SignalKind.Check : SignalKind.None;
        }

        if (!int.TryParse(words[0], out number) || number < 1) return SignalKind.None;
        if (words.Length > 1)
        {
            var parts = words[1].Split(':');
            if (parts.Length == 2 && int.TryParse(parts[0], out var m) && int.TryParse(parts[1], out var sec) && m >= 0 && sec is >= 0 and < 60)
                pos = (m * 60) + sec;
        }

        return SignalKind.Start;
    }
}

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
