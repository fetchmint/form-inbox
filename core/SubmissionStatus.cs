namespace FormInbox.Core
{
    /// <summary>Values of the Submission status choice (fmint_status).</summary>
    public static class SubmissionStatus
    {
        public const int Receiving = 614420000;
        public const int New = 614420001;
        public const int Converting = 614420002;
        public const int Converted = 614420003;
        public const int NeedsAttention = 614420004;
        public const int Spam = 614420005;
        public const int Failed = 614420006;

        /// <summary>Statuses ConvertSubmission may claim.</summary>
        public static bool IsClaimable(int status) => status == New || status == NeedsAttention || status == Failed;

        /// <summary>
        /// Status changes people, the relay and the plug-ins may make. Only ConvertSubmission may claim (→ Converting)
        /// or finish a conversion, and nothing leaves Converted: that is what prevents a second conversion.
        /// </summary>
        public static bool CanChange(int from, int to, bool byConverter)
        {
            if (from == to) return true;
            if (byConverter) return from == Converting || (IsClaimable(from) && to == Converting);
            switch (from)
            {
                case Receiving: return to == New || to == NeedsAttention || to == Spam;
                case New: return to == Spam || to == Failed;
                case NeedsAttention:
                case Failed: return to == New || to == Spam;
                case Spam: return to == New;
                default: return false; // Converting and Converted
            }
        }

        public static bool IsFinal(int status) => status == Converted || status == Spam || status == Failed || status == NeedsAttention;

        public static string Label(int status)
        {
            switch (status)
            {
                case Receiving: return "Receiving";
                case New: return "New";
                case Converting: return "Converting";
                case Converted: return "Converted";
                case NeedsAttention: return "Needs attention";
                case Spam: return "Spam";
                case Failed: return "Failed";
                default: return "Unknown";
            }
        }
    }

    /// <summary>Values of the Submission source choice (fmint_source).</summary>
    public static class SubmissionSource
    {
        public const int Direct = 614420000;
        public const int Api = 614420001;

        public static string Name(int source) => source == Api ? "api" : "direct";
    }

    /// <summary>Retention per final status (days), stamped as "delete after".</summary>
    public static class Retention
    {
        public const int SpamDays = 30;
        public const int ConvertedDays = 90;
        public const int OtherDays = 180;

        public static int DaysFor(int status) =>
            status == SubmissionStatus.Spam ? SpamDays :
            status == SubmissionStatus.Converted ? ConvertedDays : OtherDays;
    }
}
