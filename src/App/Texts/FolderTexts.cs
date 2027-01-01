using WaveLab.Mcp.Windows.LoudnessAccess;

namespace WaveLab.Mcp.App.Texts;

/// <summary>Texts about the folder for measuring. Only the window shows them.</summary>
internal static class FolderTexts
{
    public const string Title = "Lautheit messen";
    public const string Choose = "Ordner wählen …";
    public const string TurnOff = "Ausschalten";
    public const string Scope =
        "Clients dürfen WAV-Dateien im gewählten Ordner und in seinen Unterordnern messen. Es gehen nur lokale Ordner, und die Bridge liest nur.";

    public const string Off = "Ausgeschaltet. Es ist kein Ordner gewählt.";
    public const string UnusableStore =
        "Ausgeschaltet. Die gespeicherte Auswahl ist nicht verwendbar. Bitte den Ordner neu wählen oder ausschalten, dann wird sie gelöscht.";

    public const string Unsaved =
        "Die Änderung liess sich nicht speichern. Sie gilt nur, bis die Bridge beendet wird. Danach kann wieder die frühere Auswahl gelten.";

    private static readonly Dictionary<FolderChoiceFailure, string> Failures = new()
    {
        [FolderChoiceFailure.Network] =
            "Ordner auf einem NAS oder Netzlaufwerk gehen nicht. Bitte die Datei auf eine lokale Platte kopieren und den Ordner dort wählen.",
        [FolderChoiceFailure.WholeDrive] = "Ein ganzes Laufwerk geht nicht. Bitte einen Ordner darauf wählen.",
        // Windows names only some network drivers as such. All others, NFS for example, end here.
        [FolderChoiceFailure.Unusable] =
            "Dieser Ordner ist nicht verwendbar. Er muss sich öffnen lassen und direkt auf einer lokalen Platte liegen. "
            + "Netzlaufwerke jeder Art, Verknüpfungen zu anderen Ordnern, mit „subst“ zugeordnete Laufwerke und Ordner aus einer Cloud gehen nicht.",
    };

    public static string On(string path) => $"Eingeschaltet: {path}";

    public static string Describe(FolderChoiceFailure failure) => $"{Failures[failure]} Die bisherige Einstellung bleibt.";
}
