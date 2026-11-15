namespace ProjectLens.Infrastructure.Services.Copilot;

public sealed class AtlasReconnectRequiredException(string message) : InvalidOperationException(message);
public sealed class AtlasConfigurationException(string message) : InvalidOperationException(message);
