using System.Globalization;
using System.Text;
using LongAnimation.Core.Models;
using LongAnimation.Core.Timelines;

namespace LongAnimation.Media;

public sealed class FfmpegSceneImageComposer(FfmpegTools tools) : ISceneImageComposer
{
    public async Task GenerateAsync(SceneComposition composition, string outputPath, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath))!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".compose-{Guid.NewGuid():N}.png");
        try
        {
            var arguments = new List<string> { "-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-filter_complex_threads", "1" };
            if (composition.BackgroundPath is null)
            {
                arguments.AddRange(["-f", "lavfi", "-i", FormattableString.Invariant($"color=c=0x{composition.BackgroundColor.TrimStart('#')[..6]}:s={composition.Width}x{composition.Height}:d=1")]);
            }
            else
            {
                arguments.AddRange(["-i", composition.BackgroundPath]);
            }

            foreach (var layer in composition.Layers) arguments.AddRange(["-i", layer.ImagePath]);
            var filter = new StringBuilder();
            filter.Append(CultureInfo.InvariantCulture,
                $"[0:v]scale={composition.Width}:{composition.Height}:force_original_aspect_ratio=increase,crop={composition.Width}:{composition.Height},setsar=1,format=rgba[base0];");
            for (var index = 0; index < composition.Layers.Count; index++)
            {
                var layer = composition.Layers[index];
                var width = (int)Math.Round(composition.Width * (composition.Layers.Count > 1 ? 0.48 : 0.90));
                var height = (int)Math.Round(composition.Height * 0.70);
                var x = layer.Position switch
                {
                    StagePosition.Left => "W*0.27-w/2",
                    StagePosition.Right => "W*0.73-w/2",
                    _ => "(W-w)/2",
                };
                var y = layer.IsFace ? "H*0.46-h/2" : FormattableString.Invariant($"H*{composition.FloorFraction}-h*0.97");
                filter.Append(CultureInfo.InvariantCulture,
                    $"[{index + 1}:v]scale={width}:{height}:force_original_aspect_ratio=decrease,format=rgba[person{index}];");
                filter.Append(CultureInfo.InvariantCulture,
                    $"[base{index}][person{index}]overlay=x='{x}':y='{y}':format=auto[base{index + 1}];");
            }

            filter.Append(CultureInfo.InvariantCulture, $"[base{composition.Layers.Count}]format=rgb24[out]");
            arguments.AddRange(["-filter_complex", filter.ToString(), "-map", "[out]", "-frames:v", "1", "-update", "1", temporary]);
            var result = await ProcessRunner.RunAsync(tools.FfmpegPath, arguments, directory, null, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0 || !File.Exists(temporary))
            {
                throw new InvalidOperationException("FFmpeg không ghép được ảnh: " + result.ErrorTail(6));
            }

            File.Move(temporary, outputPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
