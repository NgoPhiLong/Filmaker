using LongAnimation.Core.Json;
using LongAnimation.Core.Models;
using LongAnimation.Core.Studio;
using LongAnimation.Core.Validation;

namespace LongAnimation.Tests.TestSupport;

/// <summary>
/// Minimal studio folder in %TEMP%: <c>brand/brand.json</c> (+ dummy font/sfx files) and
/// <c>characters/long/character.json</c>, loaded through <see cref="StudioLibrary.Load"/>.
/// </summary>
public sealed class StudioFixture : IDisposable
{
    private readonly TempDirectory _temp;

    public StudioFixture()
        : this(TestData.Brand(), TestData.Character(), brokenCharacter: false)
    {
    }

    private StudioFixture(Brand brand, Character character, bool brokenCharacter)
    {
        _temp = new TempDirectory("studio");
        try
        {
            StudioJson.WriteFile(_temp.Combine("brand/brand.json"), brand);
            foreach (var font in brand.Fonts)
            {
                _temp.WriteBytes("brand/" + font.File, [0, 1, 0, 0]);
            }

            foreach (var item in brand.Audio.SfxLibrary.Concat(brand.Audio.MusicLibrary).Where(i => i.File is not null))
            {
                _temp.WriteBytes("brand/" + item.File, [(byte)'R', (byte)'I', (byte)'F', (byte)'F']);
            }

            StudioJson.WriteFile(_temp.Combine($"characters/{character.Id}/character.json"), character);
            if (brokenCharacter)
            {
                _temp.WriteText("characters/ghost/character.json", "{ this is not json");
            }

            LoadReport = new ValidationReport();
            Library = StudioLibrary.Load(Root, LoadReport, checkFiles: false)
                ?? throw new InvalidOperationException("Test studio failed to load:" + Environment.NewLine + LoadReport.Describe());
        }
        catch
        {
            _temp.Dispose();
            throw;
        }
    }

    public static StudioFixture Create(Brand? brand = null, Character? character = null, bool brokenCharacter = false) =>
        new(brand ?? TestData.Brand(), character ?? TestData.Character(), brokenCharacter);

    public string Root => _temp.Root;

    public TempDirectory Temp => _temp;

    public StudioLibrary Library { get; }

    public ValidationReport LoadReport { get; }

    public void Dispose() => _temp.Dispose();
}
