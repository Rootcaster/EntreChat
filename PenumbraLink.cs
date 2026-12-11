using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Penumbra.Api.Enums;
using Penumbra.Api.IpcSubscribers;

namespace EntreChat;

/// <summary>
/// Liaison avec Penumbra : lire les mods et leurs options, et changer l'état d'un mod pendant une chorégraphie.
/// Tout passe par des réglages temporaires : la configuration enregistrée du joueur n'est jamais modifiée,
/// et <see cref="Restore"/> remet les mods comme avant.
/// </summary>
public sealed class PenumbraLink
{
    /// <summary>Nom sous lequel Penumbra affiche nos réglages temporaires.</summary>
    private const string Source = "EntreChat";

    private readonly ApiVersion apiVersion;
    private readonly GetModList getModList;
    private readonly GetAvailableModSettings getAvailable;
    private readonly GetCollectionForObject getCollection;
    private readonly GetCurrentModSettingsWithTemp getCurrent;
    private readonly SetTemporaryModSettingsPlayer setTemporary;
    private readonly RemoveTemporaryModSettingsPlayer removeTemporary;
    private readonly RedrawObject redraw;

    /// <summary>Les mods auxquels nous avons donné un réglage temporaire : dossier et nom.</summary>
    private readonly HashSet<(int Index, string Directory, string Name)> touched = [];
    private List<(string Directory, string Name)>? mods;
    private DateTime modsRead = DateTime.MinValue;
    private readonly Dictionary<string, IReadOnlyDictionary<string, (string[] Options, GroupType Type)>?> groups = new();

    public PenumbraLink(IDalamudPluginInterface pi)
    {
        this.apiVersion = new ApiVersion(pi);
        this.getModList = new GetModList(pi);
        this.getAvailable = new GetAvailableModSettings(pi);
        this.getCollection = new GetCollectionForObject(pi);
        this.getCurrent = new GetCurrentModSettingsWithTemp(pi);
        this.setTemporary = new SetTemporaryModSettingsPlayer(pi);
        this.removeTemporary = new RemoveTemporaryModSettingsPlayer(pi);
        this.redraw = new RedrawObject(pi);
    }

    /// <summary>Vrai si des mods ont un réglage temporaire posé par nous.</summary>
    public bool HasChanges => this.touched.Count > 0;

    /// <summary>Vrai si Penumbra est installé, chargé et répond.</summary>
    public bool Available
    {
        get
        {
            try
            {
                return this.apiVersion.Invoke().Breaking >= 5;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>Les mods installés, triés par nom. Relus au plus toutes les dix secondes, ou sur demande.</summary>
    public List<(string Directory, string Name)> Mods(bool refresh = false)
    {
        if (!refresh && this.mods != null && (DateTime.UtcNow - this.modsRead).TotalSeconds < 10) return this.mods;
        this.modsRead = DateTime.UtcNow;
        try
        {
            this.mods = this.getModList.Invoke().Select(p => (p.Key, p.Value)).OrderBy(m => m.Value, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (refresh) this.groups.Clear();
        }
        catch
        {
            this.mods = [];
        }

        return this.mods;
    }

    /// <summary>Les groupes d'options d'un mod, avec leurs choix et leur type. Null si le mod est introuvable.</summary>
    public IReadOnlyDictionary<string, (string[] Options, GroupType Type)>? Groups(string directory, string name)
    {
        var key = directory + "\n" + name;
        if (this.groups.TryGetValue(key, out var known)) return known;
        try
        {
            known = this.getAvailable.Invoke(directory, name);
        }
        catch
        {
            known = null;
        }

        return this.groups[key] = known;
    }

    /// <summary>
    /// Place de la mascotte du joueur dans la table des objets du jeu, ou -1 s'il n'en a pas de sortie.
    /// Le jeu range la mascotte juste après son propriétaire.
    /// </summary>
    public static int MinionIndex()
    {
        var me = Plugin.ObjectTable[0];
        var pet = Plugin.ObjectTable[1];
        return me != null && pet != null && pet.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Companion && pet.OwnerId == me.EntityId ? 1 : -1;
    }

    /// <summary>Redessine seulement la mascotte du joueur. Rend faux s'il n'en a pas de sortie ou si Penumbra ne répond pas.</summary>
    public bool RedrawMinion()
    {
        var index = MinionIndex();
        if (index < 0) return false;
        try
        {
            this.redraw.Invoke(index);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Donne à un groupe d'options d'un mod les choix voulus, puis redessine ce qui est demandé :
    /// 0 = le personnage, 1 = la mascotte seule, 2 = les deux, 3 = rien.
    /// Rend un message à afficher si quelque chose empêche le changement, sinon une chaîne vide.
    /// </summary>
    public string Apply(string directory, string name, string group, IReadOnlyList<string> options, int target)
    {
        var minion = MinionIndex();
        var indices = new List<int>();
        if (target != 1) indices.Add(0);
        if (target is 1 or 2)
        {
            if (minion >= 0) indices.Add(minion);
            else if (target == 1) return "aucune mascotte sortie";
        }

        try
        {
            // Le personnage et sa mascotte peuvent dépendre de collections différentes : chacun reçoit le réglage dans la sienne.
            var done = new HashSet<Guid>();
            foreach (var index in indices)
            {
                var (valid, _, collection) = this.getCollection.Invoke(index);
                if (!valid) return index == 0 ? "personnage introuvable" : "mascotte introuvable";
                if (done.Add(collection.Id))
                {
                    var problem = this.ApplyTo(index, collection.Id, directory, name, group, options);
                    if (problem.Length > 0) return problem;
                }

                if (target != 3) this.redraw.Invoke(index);
            }

            return "";
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Appel à Penumbra impossible.");
            return "Penumbra ne répond pas";
        }
    }

    private string ApplyTo(int index, Guid collection, string directory, string name, string group, IReadOnlyList<string> options)
    {
        var (ec, current) = this.getCurrent.Invoke(collection, directory, name);
        if (ec is PenumbraApiEc.ModMissing) return "mod introuvable dans ton Penumbra";
        if (current == null) return "mod jamais activé dans ta collection";
        var (enabled, priority, settings, _, _) = current.Value;
        if (!enabled) return "mod désactivé dans ta collection";

        // Penumbra attend l'état complet du mod : on reprend tous ses groupes et on ne change que celui demandé.
        var wanted = settings.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value.ToList());
        wanted[group] = options.ToList();
        ec = this.setTemporary.Invoke(index, directory, false, true, priority, wanted, Source, 0, name);
        switch (ec)
        {
            case PenumbraApiEc.Success:
            case PenumbraApiEc.NothingChanged:
                this.touched.Add((index, directory, name));
                return "";
            case PenumbraApiEc.OptionGroupMissing:
                return $"groupe d'options « {group} » introuvable";
            case PenumbraApiEc.OptionMissing:
                return "option introuvable dans ce groupe";
            case PenumbraApiEc.TemporarySettingDisallowed:
                return "un autre plugin verrouille déjà ce mod";
            default:
                return $"refusé par Penumbra ({ec})";
        }
    }

    /// <summary>Retire tous nos réglages temporaires : les mods reviennent à l'état enregistré du joueur.</summary>
    public void Restore()
    {
        if (this.touched.Count == 0) return;
        try
        {
            foreach (var (index, directory, name) in this.touched) this.removeTemporary.Invoke(index, directory, 0, name);
            foreach (var index in this.touched.Select(t => t.Index).Distinct()) this.redraw.Invoke(index);
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Retour des mods à leur état d'avant impossible.");
        }

        this.touched.Clear();
    }
}
