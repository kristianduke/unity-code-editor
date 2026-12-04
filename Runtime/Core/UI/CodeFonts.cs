using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.TextCore.Text;

namespace Hitbox.Code
{
    /// <summary>
    /// Turns a font file into the font asset the editor draws with, one per tab width.
    /// </summary>
    /// <remarks>
    /// UI Toolkit will make a font asset from a font file by itself, but that asset is out of
    /// reach, and with it the one setting a code editor cannot do without: how wide a tab is.
    /// Unity's default is ten spaces. Making the asset here lets the tab width follow the
    /// editor's indent options.
    /// <para>
    /// The assets are shared by every editor and are never saved. They are deliberately not
    /// marked to survive an unload of unused assets: after a domain reload nothing refers to
    /// them any more, and Unity clears them away the next time it unloads unused assets. In
    /// the Editor, where scripts reload often and each asset holds an atlas texture, they are
    /// destroyed just before the reload instead of being left to pile up until then.
    /// </para>
    /// </remarks>
    internal static class CodeFonts
    {
        #region Fields

        public const int MinTabSize = 1;
        public const int MaxTabSize = 16;

        private const HideFlags AssetFlags = HideFlags.HideInHierarchy | HideFlags.HideInInspector | HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;

        private static readonly Dictionary<Key, FontAsset> Cache = new Dictionary<Key, FontAsset>();

        #endregion

        #region Methods

        /// <summary>
        /// The font asset for <paramref name="font"/> with tab stops every
        /// <paramref name="tabSize"/> characters.
        /// </summary>
        /// <returns>Null when Unity cannot build an asset from the font, which happens when
        /// the font was imported without its data.</returns>
        public static FontAsset Get(Font font, int tabSize)
        {
            if (font == null) return null;

            tabSize = Mathf.Clamp(tabSize, MinTabSize, MaxTabSize);

            var key = new Key(font, tabSize);

            if (Cache.TryGetValue(key, out FontAsset asset) && asset != null) return asset;

            asset = FontAsset.CreateFontAsset(font);

            if (asset == null)
            {
                Cache.Remove(key);
                return null;
            }

            asset.name = font.name + " (code, tab " + tabSize + ")";
            asset.hideFlags = AssetFlags;

            // A tab advances to the next multiple of this many space widths.
            asset.tabMultiple = (byte)tabSize;

            // One atlas fills up quickly once comments bring in other scripts.
            asset.isMultiAtlasTexturesEnabled = true;

            if (asset.material != null) asset.material.hideFlags = AssetFlags;

            Texture2D[] atlases = asset.atlasTextures;

            if (atlases != null)
            {
                foreach (Texture2D atlas in atlases)
                {
                    if (atlas != null) atlas.hideFlags = AssetFlags;
                }
            }

            Cache[key] = asset;
            return asset;
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void DestroyBeforeReload()
        {
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += DestroyAll;
        }

        private static void DestroyAll()
        {
            foreach (FontAsset asset in Cache.Values)
            {
                if (asset == null) continue;

                Texture2D[] atlases = asset.atlasTextures;

                if (asset.material != null) UnityEngine.Object.DestroyImmediate(asset.material);

                if (atlases != null)
                {
                    foreach (Texture2D atlas in atlases)
                    {
                        if (atlas != null) UnityEngine.Object.DestroyImmediate(atlas);
                    }
                }

                UnityEngine.Object.DestroyImmediate(asset);
            }

            Cache.Clear();
        }
#endif

        // Statics outlive play mode when domain reload is switched off. The assets do too, so
        // the cache stays right; only entries for fonts that have since gone are dropped.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Prune()
        {
            var dead = new List<Key>();

            foreach (KeyValuePair<Key, FontAsset> pair in Cache)
            {
                if (pair.Key.Font == null || pair.Value == null) dead.Add(pair.Key);
            }

            foreach (Key key in dead) Cache.Remove(key);
        }

        #endregion

        #region Types

        private readonly struct Key : IEquatable<Key>
        {
            public readonly Font Font;
            public readonly int TabSize;

            public bool Equals(Key other)
            {
                return ReferenceEquals(Font, other.Font) && TabSize == other.TabSize;
            }

            public override bool Equals(object obj)
            {
                return obj is Key other && Equals(other);
            }

            public override int GetHashCode()
            {
                return (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Font) * 397) ^ TabSize;
            }

            public Key(Font font, int tabSize)
            {
                Font = font;
                TabSize = tabSize;
            }
        }

        #endregion
    }
}
