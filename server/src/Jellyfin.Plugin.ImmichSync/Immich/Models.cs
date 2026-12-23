namespace Jellyfin.Plugin.ImmichSync.Immich;

// Only fields present in both Immich 3.4 and 4.0. See docs/research/03-immich-api.md.
public record SharedLinkResponse(ImmichAlbum? Album);

public record ImmichAlbum(Guid Id, string AlbumName, int AssetCount);

/// <summary>UpdatedAt and Visibility are missing when the share link hides metadata.</summary>
public record ImmichAsset(
    Guid Id,
    string Type,
    DateTimeOffset LocalDateTime,
    DateTimeOffset? UpdatedAt,
    string? Visibility,
    string? Thumbhash,
    Guid? LivePhotoVideoId);

public record SearchResponse(SearchAssets Assets);

public record SearchAssets(IReadOnlyList<ImmichAsset> Items, string? NextPage);
