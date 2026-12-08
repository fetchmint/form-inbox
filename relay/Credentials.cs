using Azure.Core;
using Azure.Identity;

namespace FormInbox.Relay;

public static class Credentials
{
    /// <summary>
    /// In Azure the user-assigned managed identity (its client id is set); locally <see cref="DefaultAzureCredential"/>
    /// with the developer's own sign-in.
    /// </summary>
    public static TokenCredential Create(string? managedIdentityClientId) =>
        string.IsNullOrWhiteSpace(managedIdentityClientId)
            ? new DefaultAzureCredential()
            : new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(managedIdentityClientId));
}
