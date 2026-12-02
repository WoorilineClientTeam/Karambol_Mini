using System.Text;

namespace Karambol.Core.Net
{
    /// <summary>Player names as typed or received: one tidy line, short enough to show everywhere.</summary>
    public static class PlayerNames
    {
        /// <summary>Most characters in a name (fits a player panel; longer text there shrinks to fit).</summary>
        public const int MaxLength = 12;

        /// <summary>
        /// Trims, drops control characters and anything outside the Basic Multilingual Plane (emoji and the like,
        /// which the game's fonts cannot draw), turns runs of spaces into one, and cuts it to
        /// <see cref="MaxLength"/>. Returns "" when nothing is left.
        /// </summary>
        public static string Clean(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return "";
            }

            var sb = new StringBuilder(raw.Length);
            bool space = false;
            foreach (char c in raw)
            {
                if (char.IsWhiteSpace(c))
                {
                    space = sb.Length > 0;
                    continue;
                }

                if (char.IsSurrogate(c) || char.IsControl(c) || c == '\uFEFF' || (c >= '\u200B' && c <= '\u200F'))
                {
                    continue;
                }

                // A word that does not fit (with its space) is left out whole, not glued to the one before.
                if (sb.Length + (space ? 2 : 1) > MaxLength)
                {
                    break;
                }

                if (space) sb.Append(' ');
                space = false;
                sb.Append(c);
            }

            return sb.ToString();
        }
    }
}
