using System;
using Newtonsoft.Json;

namespace AstroMessengers.NINA.Plugin.Api.Models;

public sealed class RigRegistration {
    [JsonProperty("name")]           public string Name          { get; set; } = "";
    [JsonProperty("machine_id")]     public string MachineId     { get; set; } = "";
    [JsonProperty("plugin_version")] public string PluginVersion { get; set; } = "";
    [JsonProperty("nina_version")]   public string NinaVersion   { get; set; } = "";
}

public sealed class RigResponse {
    [JsonProperty("uuid")]           public string    Uuid          { get; set; } = "";
    [JsonProperty("name")]           public string    Name          { get; set; } = "";
    [JsonProperty("machine_id")]     public string?   MachineId     { get; set; }
    [JsonProperty("last_seen_at")]   public DateTime? LastSeenAt    { get; set; }
    [JsonProperty("is_connected")]   public bool      IsConnected   { get; set; }
}

/// <summary>What the rig did with one alert: docs/CONTRACT.md §5.</summary>
public static class RigState {
    public const string Received = "received";
    public const string Started  = "started";
    public const string Done     = "done";
    public const string Declined = "declined";
}

public sealed class RigStateReport {
    [JsonProperty("state")]  public string State  { get; set; } = "";
    [JsonProperty("detail")] public string Detail { get; set; } = "";
}
