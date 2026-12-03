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
