using CheckModsExtended.Services.Interfaces;

namespace CheckModsExtended.Tests.Fakes;

/// <summary>
/// Fake implementation of <see cref="IInitializationService"/> for testing.
/// </summary>
public sealed class FakeInitializationService : IInitializationService
{
    /// <summary>
    /// Gets a value indicating whether <see cref="RemoveLegacyApiKeyFileAsync"/> was called.
    /// </summary>
    public bool RemoveLegacyApiKeyFileCalled { get; private set; }

    /// <summary>
    /// Gets a value indicating whether <see cref="GetValidatedSptPath"/> was called.
    /// </summary>
    public bool GetValidatedSptPathCalled { get; private set; }

    /// <summary>
    /// Gets a value indicating whether <see cref="ResolveSptPath"/> was called.
    /// </summary>
    public bool ResolveSptPathCalled { get; private set; }

    /// <summary>
    /// Gets or sets the path to return from <see cref="GetValidatedSptPath"/> and <see cref="ResolveSptPath"/>.
    /// </summary>
    public string? ValidatedSptPathToReturn { get; set; } = Directory.GetCurrentDirectory();

    /// <inheritdoc />
    public Task RemoveLegacyApiKeyFileAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RemoveLegacyApiKeyFileCalled = true;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public string? GetValidatedSptPath(string[] args)
    {
        GetValidatedSptPathCalled = true;

        if (args.Length > 0 && args[0].Contains("invalid"))
        {
            return null;
        }

        return ValidatedSptPathToReturn;
    }

    /// <inheritdoc />
    public string? ResolveSptPath(string[] args)
    {
        ResolveSptPathCalled = true;

        if (args.Length > 0 && args[0].Contains("invalid"))
        {
            return null;
        }

        return ValidatedSptPathToReturn;
    }
}
