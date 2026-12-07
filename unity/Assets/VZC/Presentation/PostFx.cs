// Pure twilight post-processing constants (port of App.tsx §506). The URP
// volume in GameBootstrap reads these; GameBootstrap.SkyGradient maps dome
// elevation onto Ambience.SkyMix.

namespace VZC.Presentation
{
    public static class PostFx
    {
        public const double BloomThreshold = 0.22;
        public const double BloomIntensity = 0.9;
        public const double VignetteIntensity = 0.55;
        public const double VignetteSmoothness = 0.75;
    }
}
