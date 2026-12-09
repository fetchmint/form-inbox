using Azure.Core;
using Azure.Identity;

namespace FormInbox.Relay;

public static class Credentials
{
    /// <summary>
    /// In Azure (the platform sets IDENTITY_ENDPOINT) the user-assigned managed identity. Locally
    /// <see cref="DefaultAzureCredential"/>: a dev service principal from AZURE_TENANT_ID/AZURE_CLIENT_ID/AZURE_CLIENT_SECRET,
    /// or the developer's own Azure CLI sign-in.
    /// </summary>
    public static TokenCredential Create(string? managedIdentityClientId) =>
        string.IsNullOrWhiteSpace(managedIdentityClientId) || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IDENTITY_ENDPOINT"))
            ? new DefaultAzureCredential()
            : new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(managedIdentityClientId));
}
