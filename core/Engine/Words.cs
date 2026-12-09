using System;
using System.Linq;

namespace FormInbox.Core.Engine
{
    /// <summary>
    /// Puts table labels into English sentences. Labels Dataverse only has in another language are kept as they are,
    /// in quotes, so a sentence never mixes in a lower-cased foreign word ("create a record in \"Aanvraag\"").
    /// </summary>
    public static class Words
    {
        private static readonly string[] ConsonantSoundVowels = { "uni", "use", "usu", "uti", "eu", "one", "once", "ur" };
        private static readonly string[] VowelSoundConsonants = { "hour", "honest", "honor", "honour", "heir" };

        /// <summary>"a" or "an" for the word that follows.</summary>
        public static string Article(string word)
        {
            var w = (word ?? "").Trim().TrimStart('"').ToLowerInvariant();
            if (w.Length == 0) return "a";
            if (VowelSoundConsonants.Any(p => w.StartsWith(p, StringComparison.Ordinal))) return "an";
            if (ConsonantSoundVowels.Any(p => w.StartsWith(p, StringComparison.Ordinal))) return "a";
            return "aeiou".IndexOf(w[0]) >= 0 ? "an" : "a";
        }

        /// <summary>"kayak rental", or "\"Aanvraag\"" (already quoted by the gateway) when there's no English label.</summary>
        public static string Noun(string label, bool english) => english ? label.ToLowerInvariant() : label;

        /// <summary>"a kayak rental", "an account", or "a record in \"Aanvraag\"".</summary>
        public static string A(string label, bool english) =>
            english ? $"{Article(label)} {label.ToLowerInvariant()}" : $"a record in {label}";

        /// <summary>"a new kayak rental", or "a new record in \"Aanvraag\"".</summary>
        public static string ANew(string label, bool english) =>
            english ? $"a new {label.ToLowerInvariant()}" : $"a new record in {label}";

        /// <summary>"the kayak rental", or "the record in \"Aanvraag\"".</summary>
        public static string The(string label, bool english) =>
            english ? $"the {label.ToLowerInvariant()}" : $"the record in {label}";

        /// <summary>"created contact Jan Peeters", or "created a record in \"Aanvraag\" (No heating)".</summary>
        public static string Action(string verb, string tableLabel, bool english, string recordLabel) =>
            english
                ? $"{verb} {tableLabel.ToLowerInvariant()} {recordLabel}".TrimEnd()
                : $"{verb} a record in {tableLabel}" + (string.IsNullOrEmpty(recordLabel) ? "" : $" ({recordLabel})");
    }
}
