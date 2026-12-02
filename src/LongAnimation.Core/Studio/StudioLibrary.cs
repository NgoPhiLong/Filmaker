using LongAnimation.Core.Models;
using LongAnimation.Core.Validation;

namespace LongAnimation.Core.Studio;

public sealed record LoadedCharacter(Character Character, string FilePath)
{
    public string Directory => Path.GetDirectoryName(FilePath)!;
}

/// <summary>
/// Brand bible plus every character bible of a studio folder:
/// <c>brand/brand.json</c> and <c>characters/{id}/character.json</c>.
/// </summary>
public sealed class StudioLibrary
{
    public const string BrandRelativePath = "brand/brand.json";
    public const string CharactersFolder = "characters";
    public const string SchemasFolder = "schemas";

    private StudioLibrary(string root, Brand brand, IReadOnlyDictionary<string, LoadedCharacter> characters, IReadOnlySet<string> brokenCharacters)
    {
        Root = root;
        Brand = brand;
        Characters = characters;
        BrokenCharacterIds = brokenCharacters;
    }

    public string Root { get; }

    public Brand Brand { get; }

    public string BrandPath => Path.Combine(Root, "brand", "brand.json");

    public string BrandDirectory => Path.Combine(Root, "brand");

    public IReadOnlyDictionary<string, LoadedCharacter> Characters { get; }

    /// <summary>Folder names whose character.json exists but failed to load (already reported).</summary>
    public IReadOnlySet<string> BrokenCharacterIds { get; }

    public IReadOnlyList<string> LoadedFiles =>
        [BrandPath, .. Characters.Values.Select(c => c.FilePath)];

    public Character? FindCharacter(string id) => Characters.TryGetValue(id, out var loaded) ? loaded.Character : null;

    public string ResolveBrandFile(string relativePath) =>
        Path.GetFullPath(Path.Combine(BrandDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>Walks up from <paramref name="startPath"/> to the first folder that contains <c>brand/brand.json</c>.</summary>
    public static string? FindRoot(string startPath)
    {
        var full = Path.GetFullPath(startPath);
        var directory = File.Exists(full) ? Path.GetDirectoryName(full) : full;
        while (!string.IsNullOrEmpty(directory))
        {
            if (File.Exists(Path.Combine(directory, "brand", "brand.json")))
            {
                return directory;
            }

            directory = Path.GetDirectoryName(directory);
        }

        return null;
    }

    /// <summary>Loads and validates the library. Returns <c>null</c> when the brand bible is unusable.</summary>
    public static StudioLibrary? Load(string root, ValidationReport report, bool checkFiles)
    {
        root = Path.GetFullPath(root);
        var brandPath = Path.Combine(root, "brand", "brand.json");
        var brandSink = report.For(brandPath);
        var brand = DocumentLoader.Load<Brand>(brandPath, DocumentKind.Brand, brandSink);
        if (brand is not null)
        {
            BrandRules.Check(brand, Path.GetDirectoryName(brandPath)!, brandSink, checkFiles);
        }

        var characters = new SortedDictionary<string, LoadedCharacter>(StringComparer.Ordinal);
        var broken = new HashSet<string>(StringComparer.Ordinal);
        var charactersRoot = Path.Combine(root, CharactersFolder);
        if (Directory.Exists(charactersRoot))
        {
            foreach (var folder in Directory.EnumerateDirectories(charactersRoot).Order(StringComparer.Ordinal))
            {
                var file = Path.Combine(folder, "character.json");
                if (!File.Exists(file))
                {
                    continue;
                }

                var sink = report.For(file);
                var character = DocumentLoader.Load<Character>(file, DocumentKind.Character, sink);
                if (character is null)
                {
                    broken.Add(Path.GetFileName(folder));
                    continue;
                }

                CharacterRules.Check(character, file, sink, checkFiles);
                if (!characters.TryAdd(character.Id, new LoadedCharacter(character, file)))
                {
                    sink.Error("CHARACTER_DUPLICATE_ID", "/id", $"Id nhân vật '{character.Id}' bị trùng với một thư mục khác.");
                }
            }
        }

        return brand is null || brandSink.ErrorCount > 0
            ? null
            : new StudioLibrary(root, brand, characters, broken);
    }

    /// <summary>Path of a schema file relative to <paramref name="fromDirectory"/>, for the <c>$schema</c> property.</summary>
    public static string SchemaReference(string? studioRoot, string fromDirectory, DocumentKind kind)
    {
        var fileName = SchemaValidator.SchemaFileName(kind);
        if (studioRoot is not null)
        {
            var schemaPath = Path.Combine(studioRoot, SchemasFolder, fileName);
            if (File.Exists(schemaPath))
            {
                var relative = Path.GetRelativePath(fromDirectory, schemaPath);
                if (!Path.IsPathRooted(relative))
                {
                    return relative.Replace('\\', '/');
                }
            }
        }

        return SchemaValidator.SchemaUri(kind);
    }
}
