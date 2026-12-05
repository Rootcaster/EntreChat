using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace EntreChat;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public List<Choreography> Choreographies = [];
    public int Active;

    /// <summary>Vrai : rien n'est envoyé aux autres, tout s'affiche en écho chez soi.</summary>
    public bool Rehearsal = true;
    /// <summary>Secondes de décompte avant le début.</summary>
    public int Countdown = 3;
    /// <summary>Mot qui, lu dans le chat, lance la chorégraphie quand on attend le signal.</summary>
    public string TriggerWord = "~go";
    /// <summary>Pixels par seconde sur la frise.</summary>
    public float Zoom = 12;
    /// <summary>Secondes minimum entre deux envois : le jeu refuse les messages trop rapprochés.</summary>
    public float SendDelay = 0.3f;
    /// <summary>Mot qui, lu dans le chat, met la lecture en pause. Le mot de départ la relance.</summary>
    public string PauseWord = "~pause";
    /// <summary>Mot qui, lu dans le chat, arrête la lecture.</summary>
    public string StopWord = "~stop";
    /// <summary>Vrai : les rappels privés s'affichent aussi en grand au milieu de l'écran.</summary>
    public bool BigEcho = true;
    /// <summary>Son joué avec un rappel : 0 = aucun, 1 à 16 = les sons &lt;se.1&gt; à &lt;se.16&gt; du jeu.</summary>
    public int EchoSound;
    /// <summary>Vrai : avec un tempo réglé, les repères s'aimantent sur les temps.</summary>
    public bool SnapBeat = true;
    /// <summary>Vrai : la petite fenêtre de scène est ouverte.</summary>
    public bool StageOpen;

    // Lecture en cours, notée ici pour pouvoir la reprendre après un plantage du jeu ou du plugin.
    /// <summary>Vrai tant qu'une lecture est lancée et pas terminée.</summary>
    public bool RunActive;
    /// <summary>Index et nom de la chorégraphie lancée.</summary>
    public int RunIndex;
    public string RunName = "";
    /// <summary>Heure UTC (en ticks) à laquelle la position 0 a été ou sera jouée.</summary>
    public long RunStartTicks;
    /// <summary>Position figée si la lecture était en pause, sinon -1.</summary>
    public double RunPausedAt = -1;

    [Newtonsoft.Json.JsonIgnore]
    public Choreography ActiveChoreography
    {
        get
        {
            if (this.Choreographies.Count == 0) this.Choreographies.Add(Samples.Create());
            this.Active = Math.Clamp(this.Active, 0, this.Choreographies.Count - 1);
            return this.Choreographies[this.Active];
        }
    }

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
