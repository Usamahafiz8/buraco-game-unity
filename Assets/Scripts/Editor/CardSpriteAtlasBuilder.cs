#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;

/// <summary>
/// Builds a single Sprite Atlas containing every card sprite (4 suits × 13 ranks,
/// joker, all card backs) so the UI can render the whole deck in 1–2 draw calls
/// instead of 50+. Run via Tools → Cards → Build Card Sprite Atlas.
///
/// The atlas is created at Assets/CARDS 1/CardAtlas.spriteatlas. Re-running
/// rebuilds the contents in place so it stays in sync if sprites are added.
/// </summary>
public static class CardSpriteAtlasBuilder
{
    private const string AtlasPath = "Assets/CARDS 1/CardAtlas.spriteatlas";

    // Folders the deck art lives in. Add to this list if you add new card art.
    private static readonly string[] CardFolders =
    {
        "Assets/Cards/Cards/card front black",
        "Assets/Cards/Cards/card front black spades",
        "Assets/Cards/Cards/card front red",
        "Assets/Cards/Cards/card front red heart",
        "Assets/Cards/Cards/card back",
    };

    [MenuItem("Tools/Cards/Build Card Sprite Atlas")]
    public static void Build()
    {
        // 1. Collect every Sprite under the deck folders.
        var sprites = new List<Object>();
        var seenPaths = new HashSet<string>();

        foreach (var folder in CardFolders)
        {
            if (!AssetDatabase.IsValidFolder(folder))
            {
                Debug.LogWarning($"[CardAtlas] Skipping missing folder: {folder}");
                continue;
            }

            string[] guids = AssetDatabase.FindAssets("t:Sprite", new[] { folder });
            foreach (var guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!seenPaths.Add(path)) continue;

                // Force the importer to Sprite (2D and UI) if it isn't already —
                // an atlas can only pack textures whose Texture Type is Sprite.
                EnsureSpriteImporter(path);

                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if (sprite != null) sprites.Add(sprite);
            }
        }

        if (sprites.Count == 0)
        {
            EditorUtility.DisplayDialog(
                "Card Sprite Atlas",
                "No sprites found in the configured card folders. " +
                "Check the CardFolders list in CardSpriteAtlasBuilder.cs.",
                "OK");
            return;
        }

        // 2. Make sure the destination folder exists.
        string atlasDir = Path.GetDirectoryName(AtlasPath).Replace('\\', '/');
        if (!AssetDatabase.IsValidFolder(atlasDir))
            Directory.CreateDirectory(atlasDir);

        // 3. Create or reuse the atlas asset.
        var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(AtlasPath);
        bool isNew = atlas == null;
        if (isNew)
            atlas = new SpriteAtlas();

        // 4. Configure packing / texture / platform settings tuned for cards.
        var packing = atlas.GetPackingSettings();
        packing.enableTightPacking = false; // Cards are rectangles — tight packing wastes work.
        packing.enableRotation = false;     // Don't rotate (sprites are axis-aligned in UI).
        packing.padding = 2;                // 2px padding prevents bleeding at non-pixel-perfect scales.
        atlas.SetPackingSettings(packing);

        var texSettings = atlas.GetTextureSettings();
        texSettings.filterMode = FilterMode.Bilinear;
        texSettings.generateMipMaps = false; // UI cards don't need mipmaps.
        texSettings.sRGB = true;
        atlas.SetTextureSettings(texSettings);

        var defaultPlatform = atlas.GetPlatformSettings("DefaultTexturePlatform");
        defaultPlatform.maxTextureSize = 4096;
        defaultPlatform.format = TextureImporterFormat.Automatic;
        defaultPlatform.textureCompression = TextureImporterCompression.Compressed;
        atlas.SetPlatformSettings(defaultPlatform);

        atlas.SetIncludeInBuild(true);

        // 5. Replace contents so re-running the builder produces a clean atlas.
        var existing = atlas.GetPackables();
        if (existing != null && existing.Length > 0)
            atlas.Remove(existing);

        atlas.Add(sprites.ToArray());

        // 6. Save.
        if (isNew)
            AssetDatabase.CreateAsset(atlas, AtlasPath);
        else
            EditorUtility.SetDirty(atlas);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // 7. Pack it now so the atlas texture is ready without entering Play mode.
        SpriteAtlasUtility.PackAtlases(new[] { atlas }, EditorUserBuildSettings.activeBuildTarget);

        Debug.Log(
            $"[CardAtlas] {(isNew ? "Created" : "Rebuilt")} {AtlasPath} " +
            $"with {sprites.Count} sprites. " +
            $"Open the asset in the Inspector → Pack Preview to verify.");

        Selection.activeObject = atlas;
        EditorGUIUtility.PingObject(atlas);
    }

    [MenuItem("Tools/Cards/Build Card Sprite Atlas", true)]
    private static bool BuildValidate() => !EditorApplication.isPlayingOrWillChangePlaymode;

    /// <summary>
    /// Prepare the source PNG importer so it plays nicely with the atlas packer:
    ///   • Texture Type = Sprite (atlases silently skip non-sprite textures).
    ///   • Sprite Mode = Single (sane default for one-card-per-file art).
    ///   • Source Compression = None — the atlas re-compresses the final packed
    ///     texture itself; if the SOURCE is already compressed Unity warns
    ///     "to ensure no loss in source pixel details, please use uncompressed
    ///     format in TextureImporter." We flip it to uncompressed once here so
    ///     each card has lossless source data going into the atlas.
    /// </summary>
    private static void EnsureSpriteImporter(string assetPath)
    {
        var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer == null) return;

        bool changed = false;

        if (importer.textureType != TextureImporterType.Sprite)
        {
            importer.textureType = TextureImporterType.Sprite;
            changed = true;
        }

        if (importer.spriteImportMode == SpriteImportMode.None)
        {
            importer.spriteImportMode = SpriteImportMode.Single;
            changed = true;
        }

        // Uncompress the source so the atlas packer has full pixel quality to work
        // with. This only affects the source asset import; the runtime atlas
        // texture itself is still compressed via SetPlatformSettings above.
        if (importer.textureCompression != TextureImporterCompression.Uncompressed)
        {
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            changed = true;
        }

        if (changed)
        {
            importer.SaveAndReimport();
            Debug.Log($"[CardAtlas] Updated source importer for {assetPath} (Sprite, Uncompressed) for clean atlas packing.");
        }
    }
}
#endif
