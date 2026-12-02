using Karambol.Core.Net;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    public class PlayerNamesTests
    {
        [TestCase("  Kim  ", "Kim")]
        [TestCase("Carrom   King", "Carrom King")]
        [TestCase("a\tb\nc", "a b c")]
        [TestCase("캐롬왕", "캐롬왕")]
        [TestCase("ไทย", "ไทย")]
        [TestCase("Tiếng Việt", "Tiếng Việt")]
        [TestCase("繁體中文", "繁體中文")]
        [TestCase("", "")]
        [TestCase("   ", "")]
        [TestCase(null, "")]
        public void Clean_TidiesAName(string raw, string expected)
        {
            Assert.That(PlayerNames.Clean(raw), Is.EqualTo(expected));
        }

        [Test]
        public void Clean_CutsToTheLimit()
        {
            string name = PlayerNames.Clean("CompetentInformedCrab");

            Assert.That(PlayerNames.MaxLength, Is.EqualTo(12));
            Assert.That(name, Is.EqualTo("CompetentInf"));
        }

        [Test]
        public void Clean_DropsEmojiAndInvisibleCharacters()
        {
            Assert.That(PlayerNames.Clean("Ace🎯​!"), Is.EqualTo("Ace!"));
            Assert.That(PlayerNames.Clean("\u0007bell"), Is.EqualTo("bell"));
        }

        [Test]
        public void Clean_NeverEndsWithASpace()
        {
            // "Carrom King " would be 12 with the space; the space is only kept when a letter follows it.
            Assert.That(PlayerNames.Clean("Carrom Kings are great"), Is.EqualTo("Carrom Kings"));
            Assert.That(PlayerNames.Clean("ABCDEFGHIJK LMN"), Is.EqualTo("ABCDEFGHIJK"));
        }
    }
}
