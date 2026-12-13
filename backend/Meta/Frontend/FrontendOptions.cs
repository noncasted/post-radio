using Common;
using Newtonsoft.Json;
using Shared;

// Keeps the namespace of the old Cluster project: the stored "$type" of the frontend_config row names it.
namespace Cluster.Configs;

[GrainState(Table = "configs", State = "frontend_config", Lookup = "FrontendConfig",
    Key = GrainKeyType.String)]
public class FrontendOptions
{
    public const string AutomaticPlaylistName = "post-radio";

    public const string DefaultAdminName = "Админ";

    [JsonProperty] public string AdminName { get; private set; } = DefaultAdminName;

    public void SetAdminName(string? name) => AdminName = string.IsNullOrWhiteSpace(name) ? DefaultAdminName : name.Trim();

    [JsonProperty] public int UnfocusedChatImageOpacityPercent { get; private set; } = 40;

    public void SetUnfocusedChatImageOpacityPercent(int percent) =>
        UnfocusedChatImageOpacityPercent = Math.Clamp(percent, 0, 100);

    public float BaseVolume { get; set; } = 0.25f;
    public float MaxVolume { get; set; } = 0.5f;
    public int ImageSwitchIntervalMs { get; set; } = 8000;
    public int ImageFadeMs { get; set; } = 1000;

    // Null selects the playlist by its default name. An empty GUID explicitly selects All.
    [JsonProperty] public Guid? DefaultPlaylistId { get; private set; }

    public void SetDefaultPlaylist(Guid? playlistId) => DefaultPlaylistId = playlistId;
}
