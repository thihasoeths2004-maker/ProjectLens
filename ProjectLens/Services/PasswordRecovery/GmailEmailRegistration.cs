using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ProjectLens.Infrastructure.Email;
using ProjectLens.Shared.Services;

namespace ProjectLens.Services.PasswordRecovery;

public static class GmailEmailRegistration
{
    public static IServiceCollection AddGmailEmailDelivery(this IServiceCollection services, IConfiguration configuration,
        IHostEnvironment? environment = null)
    {
        services.AddOptions<GmailEmailOptions>().Bind(configuration.GetSection(GmailEmailOptions.SectionName))
            .Validate(options => options.IsValid(),
                "Enabled GmailEmail requires a Gmail sender, display name, and a 16-character app password from a secret store. " +
                RecoveryConfigurationDiagnostics.Describe(configuration, environment))
            .ValidateOnStart();
        services.AddSingleton<ICompanyEmailSender, GmailCompanyEmailSender>();
        return services;
    }
}
