using MuLang.Core;
using MuLang.Core.Types;

namespace MuLang.StandardLibrary;

/// <summary>Represents a standard-library structured type.</summary>
public sealed class StandardLibraryType : IStandardLibrarySymbol
{
    /// <summary>Initializes a new instance of the <see cref="StandardLibraryType" /> class.</summary>
    /// <param name="declaration">The structured type declaration.</param>
    /// <param name="minimumLanguageVersion">The minimum supported language version.</param>
    /// <param name="maximumLanguageVersion">The inclusive upper bound, or <c>null</c> for no upper bound.</param>
    /// <param name="capability">The required runtime capabilities.</param>
    /// <param name="dependencies">The direct symbol dependencies.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="declaration" /> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when declaration metadata or dependencies are invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when metadata values are not defined.</exception>
    public StandardLibraryType(
        ObjectTypeSymbol declaration,
        LanguageVersion minimumLanguageVersion = LanguageVersion.Version1,
        LanguageVersion? maximumLanguageVersion = null,
        StandardLibraryCapability capability = StandardLibraryCapability.Deterministic,
        IEnumerable<IStandardLibrarySymbol>? dependencies = null
    )
    {
        if (declaration is null)
        {
            throw new ArgumentNullException(nameof(declaration));
        }

        StandardLibrarySymbolValidation.ValidateMetadata(
            declaration.Id!,
            declaration.Name,
            minimumLanguageVersion,
            maximumLanguageVersion,
            capability
        );

        Declaration = declaration;
        MinimumLanguageVersion = minimumLanguageVersion;
        MaximumLanguageVersion = maximumLanguageVersion;
        Capability = capability;
        Dependencies = StandardLibrarySymbolValidation.CopyDependencies(dependencies, Id);
    }

    /// <summary>Gets the structured type declaration.</summary>
    public ObjectTypeSymbol Declaration { get; }

    /// <inheritdoc />
    public string Id => Declaration.Id!;

    /// <inheritdoc />
    public string Name => Declaration.Name;

    /// <inheritdoc />
    public LanguageVersion MinimumLanguageVersion { get; }

    /// <inheritdoc />
    public LanguageVersion? MaximumLanguageVersion { get; }

    /// <inheritdoc />
    public StandardLibraryCapability Capability { get; }

    /// <inheritdoc />
    public IReadOnlyList<IStandardLibrarySymbol> Dependencies { get; }
}
