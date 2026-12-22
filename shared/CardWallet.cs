using System;
using System.Collections.Generic;
using System.Linq;

namespace Ame.Packages
{
    /// <summary>Rules for aime.cards shared by the launcher and the game. Cards are name / access code pairs.</summary>
    internal static class CardWallet
    {
        internal static string Digits(string code) => new string((code ?? "").Where(c => c >= '0' && c <= '9').ToArray());
        internal static bool IsCode(string code) => Digits(code).Length == 20;

        /// <summary>The card the kernel swipes: <paramref name="active"/> as a code or a card name, else the first card.</summary>
        internal static string Active(string active, IEnumerable<KeyValuePair<string, string>> cards)
        {
            if (IsCode(active)) return Digits(active);
            var wallet = cards.Where(c => IsCode(c.Value)).ToList();
            var named = wallet.FirstOrDefault(c => string.Equals(c.Key, active, StringComparison.OrdinalIgnoreCase));
            return Digits(named.Value ?? wallet.FirstOrDefault().Value);
        }

        /// <summary>
        /// A name no other card has. The access code is the card: a new code under a name already in use is a second
        /// card, never a new number for the first one.
        /// </summary>
        internal static string FreeName(string wanted, string code, IEnumerable<KeyValuePair<string, string>> cards)
        {
            var taken = new HashSet<string>(cards.Where(c => Digits(c.Value) != Digits(code)).Select(c => c.Key ?? ""), StringComparer.OrdinalIgnoreCase);
            string name = string.IsNullOrWhiteSpace(wanted) ? "Card " + Digits(code).Substring(16) : wanted.Trim();
            string free = name;
            for (int n = 2; taken.Contains(free); n++) free = name + " " + n;
            return free;
        }
    }
}
