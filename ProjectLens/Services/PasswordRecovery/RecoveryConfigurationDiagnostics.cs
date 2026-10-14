using Microsoft.Extensions.Configuration.Json;

namespace ProjectLens.Services.PasswordRecovery;

internal static class RecoveryConfigurationDiagnostics
{
    public static string Describe(IConfiguration configuration, IHostEnvironment? environment)
    {
        var userSecretsProvider = (configuration as IConfigurationRoot)?.Providers
            .OfType<JsonConfigurationProvider>().FirstOrDefault(provider =>
                string.Equals(provider.Source.Path, "secrets.json", StringComparison.OrdinalIgnoreCase));
        var userSecretsFile = userSecretsProvider?.Source.FileProvider?.GetFileInfo("secrets.json");
        var userSecretPasswordPresent = userSecretsProvider is not null &&
            userSecretsProvider.TryGet("GmailEmail:AppPassword", out var password) && !string.IsNullOrWhiteSpace(password);
        var userSecretKeyPresent = userSecretsProvider is not null &&
            userSecretsProvider.TryGet("PasswordRecovery:DigestKey", out var key) && !string.IsNullOrWhiteSpace(key);

        return $"Environment: {environment?.EnvironmentName ?? "unknown"}. " +
            $"Content root: {environment?.ContentRootPath ?? "unknown"}. " +
            $"Development user-secret provider: {(userSecretsProvider is not null ? "registered" : "not registered")}. " +
            $"User-secret file: {userSecretsFile?.PhysicalPath ?? "unavailable"}; exists: {userSecretsFile?.Exists == true}. " +
            $"User-secret file contains app password: {userSecretPasswordPresent}; recovery key: {userSecretKeyPresent}. " +
            $"GmailEmail:AppPassword is {(string.IsNullOrWhiteSpace(configuration["GmailEmail:AppPassword"]) ? "missing" : "set")}. " +
            $"PasswordRecovery:DigestKey is {(string.IsNullOrWhiteSpace(configuration["PasswordRecovery:DigestKey"]) ? "missing" : "set")}. " +
            "For local Visual Studio launches, use Development and this project's Manage User Secrets. " +
            "For other environments, provision the secrets through the host's configuration.";
    }
}
