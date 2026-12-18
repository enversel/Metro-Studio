namespace MetroStudio
{
    // Keep the legacy probe fixtures available to developers without letting
    // settings saved by a test build enable them in a released build.
    internal static class ReleaseDiagnostics
    {
        internal static bool VanillaB1 => false;
        internal static bool VanillaB1Clone => false;
    }
}
