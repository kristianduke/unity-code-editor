using System;
using System.IO;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using PackageSource = UnityEditor.PackageManager.PackageSource;

namespace Hitbox.Code.Editor
{
    /// <summary>
    /// A document stored in a text asset of the project: a script, a Python file, anything the
    /// asset database knows by a GUID.
    /// </summary>
    /// <remarks>
    /// The asset is known by its GUID, not its path, so renaming or moving it while it is open
    /// changes nothing: unsaved edits and the caret stay with it. After a write the asset is
    /// reimported, which for a script is what starts the recompile.
    /// </remarks>
    public sealed class AssetFileSource : FileDocumentSource
    {
        #region Fields

        private readonly string _guid;

        private string _lastAssetPath;

        #endregion

        #region Properties

        /// <summary>The asset's GUID.</summary>
        public string Guid => _guid;

        /// <summary>
        /// The asset's path in the project, such as <c>Assets/Scripts/Player.cs</c>. When the
        /// asset has been deleted this is where it last was.
        /// </summary>
        public string AssetPath
        {
            get
            {
                string path = AssetDatabase.GUIDToAssetPath(_guid);

                if (!string.IsNullOrEmpty(path)) _lastAssetPath = path;

                return _lastAssetPath;
            }
        }

        public override string Path => System.IO.Path.GetFullPath(AssetPath);

        public override string PersistentKey => _guid;

        /// <summary>
        /// True for a file that is marked read-only and for anything in a package that Unity
        /// keeps in its cache, where an edit would be undone the next time the package resolves.
        /// </summary>
        public override bool IsReadOnly
        {
            get
            {
                if (base.IsReadOnly) return true;

                PackageInfo package = PackageInfo.FindForAssetPath(AssetPath);

                return package != null && package.source != PackageSource.Embedded && package.source != PackageSource.Local;
            }
        }

        #endregion

        #region Methods

        public override bool TryWrite(string text, out string contentHash)
        {
            if (!base.TryWrite(text, out contentHash)) return false;

            AssetDatabase.ImportAsset(AssetPath);

            return true;
        }

        /// <summary>
        /// A source for an asset, or null when the object is not an asset stored in a file of
        /// its own.
        /// </summary>
        public static AssetFileSource FromAsset(UnityEngine.Object asset)
        {
            return asset != null ? FromPath(AssetDatabase.GetAssetPath(asset)) : null;
        }

        /// <summary>A source for the asset at a project path, or null when there is none.</summary>
        public static AssetFileSource FromPath(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath) || AssetDatabase.IsValidFolder(assetPath) || !File.Exists(assetPath)) return null;

            string guid = AssetDatabase.AssetPathToGUID(assetPath);

            return string.IsNullOrEmpty(guid) ? null : new AssetFileSource(guid, assetPath);
        }

        /// <summary>A source for the asset with a GUID, or null when the project has no such asset.</summary>
        public static AssetFileSource FromGuid(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return null;

            string path = AssetDatabase.GUIDToAssetPath(guid);

            return string.IsNullOrEmpty(path) ? null : new AssetFileSource(guid, path);
        }

        #endregion

        #region Constructors

        private AssetFileSource(string guid, string assetPath) : base(assetPath)
        {
            _guid = guid ?? throw new ArgumentNullException(nameof(guid));
            _lastAssetPath = assetPath;
        }

        #endregion
    }
}
