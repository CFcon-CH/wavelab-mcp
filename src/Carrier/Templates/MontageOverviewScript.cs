using WaveLab.Mcp.Carrier.Envelope;
using WaveLab.Mcp.Carrier.Live;

namespace WaveLab.Mcp.Carrier.Templates;

public static class MontageOverviewScript
{
    public static string Build(ResponseContext context, string carrierPath, ReadOnlySpan<int> signs, string montagePath) =>
        CarrierSelftestScript.BuildBound(context, carrierPath, signs, montagePath, """
            // WaveLab assumption: the open result supports reads without activation and may refer to in-memory edits.
            var montage = workspace.openMontage(value);
            if (!montage) return;
            var payload = {
                sample_rate: montage.sampleRate(),
                length_samples: montage.size(),
                tracks: montage.numTracks(),
                channels: montage.numChannels(),
                first_clip: null
            };
            var clip = montage.firstClip();
            if (clip) {
                payload.first_clip = {
                    name: montage.clipName(clip),
                    position_samples: montage.clipPosition(clip),
                    length_samples: montage.clipSize(clip)
                };
            }
            return payload;
            """);
}
