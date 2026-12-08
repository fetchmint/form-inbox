namespace FormInbox.Plugins
{
    /// <summary>Logical names of the Form Inbox tables and columns.</summary>
    internal static class Schema
    {
        public const string WebForm = "fmint_webform";
        public const string Submission = "fmint_submission";
        public const string Rule = "fmint_rule";

        public static class WebFormColumns
        {
            public const string Id = "fmint_webformid";
            public const string Name = "fmint_name";
            public const string Locale = "fmint_locale";
            public const string NotifyTeam = "fmint_notifyteamid";
            public const string ApiKeyHash = "fmint_apikeyhash";
            public const string ApiKeyPrefix = "fmint_apikeyprefix";
        }

        public static class SubmissionColumns
        {
            public const string Id = "fmint_submissionid";
            public const string Name = "fmint_name";
            public const string WebForm = "fmint_webformid";
            public const string ReceivedOn = "fmint_receivedon";
            public const string Source = "fmint_source";
            public const string Status = "fmint_status";
            public const string Payload = "fmint_payload";
            public const string RelayVersion = "fmint_relayversion";
            public const string SenderEmail = "fmint_senderemail";
            public const string Contact = "fmint_contactid";
            public const string Rule = "fmint_ruleid";
            public const string Trace = "fmint_trace";
            public const string Outcome = "fmint_outcome";
            public const string CreatedRecords = "fmint_createdrecords";
            public const string ConvertedBy = "fmint_convertedby";
            public const string ConvertedOn = "fmint_convertedon";
            public const string DeleteAfter = "fmint_deleteafter";
        }

        public static class RuleColumns
        {
            public const string Id = "fmint_ruleid";
            public const string Name = "fmint_name";
            public const string WebForm = "fmint_webformid";
            public const string Order = "fmint_order";
            public const string Active = "fmint_active";
            public const string Definition = "fmint_definition";
            public const string Summary = "fmint_summary";
        }

        public const string ServiceRole = "Form Inbox Service";
        public const string SolutionName = "FormInbox";
        public const int OutcomeMaxLength = 4000;
    }
}
