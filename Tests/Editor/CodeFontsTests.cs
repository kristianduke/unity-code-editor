using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.Text;

namespace Hitbox.Code.Tests
{
    public sealed class CodeFontsTests
    {
        #region Methods

        [Test]
        public void BundledFont_IsFoundInResources()
        {
            Assert.IsNotNull(LoadFont());
        }

        [Test]
        public void Get_SetsTheTabWidth()
        {
            FontAsset asset = CodeFonts.Get(LoadFont(), 4);

            Assert.IsNotNull(asset);
            Assert.AreEqual(4, asset.tabMultiple);
        }

        [Test]
        public void Get_SharesOneAssetPerFontAndTabWidth()
        {
            Font font = LoadFont();

            Assert.AreSame(CodeFonts.Get(font, 4), CodeFonts.Get(font, 4));
            Assert.AreNotSame(CodeFonts.Get(font, 4), CodeFonts.Get(font, 2));
        }

        [Test]
        public void Get_KeepsTheTabWidthWithinReason()
        {
            Font font = LoadFont();

            Assert.AreEqual(CodeFonts.MinTabSize, CodeFonts.Get(font, 0).tabMultiple);
            Assert.AreEqual(CodeFonts.MaxTabSize, CodeFonts.Get(font, 500).tabMultiple);
        }

        [Test]
        public void Get_WithoutAFontGivesNull()
        {
            Assert.IsNull(CodeFonts.Get(null, 4));
        }

        [Test]
        public void Assets_AreNeverSaved()
        {
            FontAsset asset = CodeFonts.Get(LoadFont(), 4);

            Assert.AreNotEqual(HideFlags.None, asset.hideFlags & HideFlags.DontSaveInEditor);
            Assert.AreNotEqual(HideFlags.None, asset.hideFlags & HideFlags.DontSaveInBuild);
        }

        private static Font LoadFont()
        {
            return Resources.Load<Font>("Hitbox.Code/JetBrainsMonoNL-Regular");
        }

        #endregion
    }
}
