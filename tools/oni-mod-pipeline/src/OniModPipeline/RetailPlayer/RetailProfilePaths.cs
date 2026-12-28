namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Account paths shared by read-only inspection and retail attempts. Resolving them creates nothing.</summary>
internal sealed record RetailProfilePaths(string Profile, string Documents, string AppData)
{
    internal string KleiRoot => Path.Combine(Documents, "Klei", "OxygenNotIncluded");
    internal string PersistentData => Path.Combine(Profile, "AppData", "LocalLow", "Klei", "Oxygen Not Included");
    internal string LeaseRoot => Path.Combine(AppData, "MaksymShostak", "OniPlayerTests");
    internal string ProductDirectory => Path.Combine(KleiRoot, "mods", "Local", RetailAcceptanceCandidate.ProductDirectoryName);
    internal string CompanionDirectory => Path.Combine(KleiRoot, "mods", "Local", "OniPlayerTests");

    internal static RetailProfilePaths Current()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (new[] { profile, documents, appData }.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("The Windows user profile and known folders must be available.");
        return new(profile, documents, appData);
    }
}
