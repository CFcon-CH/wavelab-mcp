namespace WaveLab.Mcp.Contracts.Errors;

/// <summary>Exactly one row per <see cref="ErrorCode"/>.</summary>
public static class ErrorCatalog
{
    private static readonly Dictionary<ErrorCode, ErrorEntry> Rows = new ErrorEntry[]
    {
        // Bridge start and connection, before the first order
        new(ErrorCode.SessionInUse, ErrorPhase.Connection, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction,
            "In dieser Anmeldesitzung läuft bereits eine Bridge. Bitte diese verwenden oder zuerst beenden."),
        new(ErrorCode.PortInUse, ErrorPhase.Connection, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction,
            "Der Port der Bridge ist durch ein anderes Programm oder eine andere Anmeldesitzung belegt."),
        new(ErrorCode.BridgeNotRunning, ErrorPhase.Connection, OrderEffect.None, BlockScope.None, NextStep.NewConnectionAttempt,
            "Die Bridge-App läuft nicht. Bitte die Bridge-App starten."),
        new(ErrorCode.ClientNotAuthorized, ErrorPhase.Connection, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction,
            "Die Bridge hat den Ausweis dieses Clients abgelehnt."),
        new(ErrorCode.ProtocolMismatch, ErrorPhase.Connection, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction,
            "Adapter und Bridge verwenden verschiedene Protokollversionen. Bitte beide auf denselben Stand bringen."),
        new(ErrorCode.Disconnected, ErrorPhase.Connection, OrderEffect.None, BlockScope.None, NextStep.NewConnectionAttempt,
            "Es besteht keine geprüfte Verbindung zur Bridge. Mit diesem Aufruf wurde kein Auftrag gesendet."),

        // Acceptance and queue
        new(ErrorCode.InvalidArguments, ErrorPhase.Acceptance, OrderEffect.None, BlockScope.None, NextStep.CorrectedRequest,
            "Die Angaben zum Aufruf sind ungültig. Der Auftrag wurde nicht angenommen."),
        new(ErrorCode.NotReady, ErrorPhase.Acceptance, OrderEffect.None, BlockScope.None, NextStep.NewRequest,
            "WaveLab ist nicht bereit. Der Auftrag wurde nicht angenommen."),
        new(ErrorCode.QueueFull, ErrorPhase.Acceptance, OrderEffect.None, BlockScope.None, NextStep.NewRequest,
            "Alle Warteplätze sind belegt. Der Auftrag wurde nicht angenommen."),
        new(ErrorCode.ExpiredBeforeDispatch, ErrorPhase.Queue, OrderEffect.None, BlockScope.None, NextStep.NewRequest,
            "Die Wartezeit ist abgelaufen. Der Auftrag wurde nicht ausgeführt."),
        new(ErrorCode.NotDispatched, ErrorPhase.Queue, OrderEffect.None, BlockScope.None, NextStep.NewRequest,
            "Der Auftrag wurde nicht ausgeführt."),

        // Checks before anything can change
        new(ErrorCode.Conflict, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.CorrectedRequest,
            "Der Auftrag passt nicht zum vorgefundenen Stand oder zu einem bereits bekannten Auftrag. Es wurde nichts geändert."),
        new(ErrorCode.SnapshotStale, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.CorrectedRequest,
            "Die Momentaufnahme ist veraltet. Bitte neu lesen."),
        new(ErrorCode.StartForbidden, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction,
            "WaveLab darf nicht gestartet werden. Der Vorgang wurde vor dem Start abgebrochen."),
        new(ErrorCode.WaveLabAlreadyRunning, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction,
            "WaveLab läuft bereits. Es wurde kein zweites gestartet. Bitte speichere deine Arbeit, schliesse WaveLab und verbinde dich dann erneut."),
        new(ErrorCode.ProcessListIncomplete, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction,
            "Die Prozessliste konnte nicht vollständig gelesen werden. WaveLab wurde nicht gestartet. Bitte prüfe, ob WaveLab geschlossen ist, und verbinde dich dann erneut."),
        new(ErrorCode.PredecessorUnresolved, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Session, NextStep.AfterRelease,
            "Ein früherer Auftrag ist ungeklärt. Die Sitzung bleibt gesperrt, bis er in der Bridge-App geklärt ist."),
        new(ErrorCode.JournalMissing, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Session, NextStep.AfterRelease,
            "Das Journal fehlt oder ist leer. Die Sitzung bleibt gesperrt."),
        new(ErrorCode.JournalUnreadable, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Session, NextStep.AfterRelease,
            "Das Journal ist nicht lesbar. Die Sitzung bleibt gesperrt."),
        new(ErrorCode.JournalUnwritable, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Session, NextStep.AfterRelease,
            "Das Journal ist nicht beschreibbar. Der Auftrag wurde nicht ausgeführt, die Sitzung bleibt gesperrt."),
        new(ErrorCode.InstallationUnproven, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Session, NextStep.AfterRelease,
            "Eine Erstinstallation ist nicht belegt. Die Sitzung bleibt gesperrt."),
        new(ErrorCode.ProfileMismatch, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Capability, NextStep.AfterRelease,
            "Diese WaveLab-Version passt nicht zum geprüften Profil. Die Funktion bleibt gesperrt."),
        new(ErrorCode.PresetMismatch, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Capability, NextStep.AfterRelease,
            "Das Formatpreset fehlt oder wurde geändert. Die Funktion bleibt gesperrt."),

        // Activation
        new(ErrorCode.ClassNotRegistered, ErrorPhase.Activation, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction,
            "Die Schnittstelle von WaveLab ist auf diesem Rechner nicht registriert."),
        new(ErrorCode.StartFailed, ErrorPhase.Activation, OrderEffect.Settled, BlockScope.None, NextStep.AfterUserAction,
            "WaveLab wurde nicht rechtzeitig bereit. Der Startvorgang ist abgeschlossen, bitte WaveLab prüfen."),
        new(ErrorCode.AccessDenied, ErrorPhase.Activation, OrderEffect.Possible, BlockScope.Session, NextStep.NoRepeat,
            "Der Zugriff auf WaveLab wurde verweigert. Ob WaveLab dennoch startet, ist offen. Den Stand zeigt die Bridge-App."),

        // After dispatch
        new(ErrorCode.OutcomeUnknown, ErrorPhase.Execution, OrderEffect.Possible, BlockScope.Session, NextStep.NoRepeat,
            "Der Ausgang ist unbekannt. Der Auftrag wird nicht wiederholt. Den Stand zeigt die Bridge-App."),
        new(ErrorCode.VerificationFailed, ErrorPhase.Verification, OrderEffect.Possible, BlockScope.Session, NextStep.NoRepeat,
            "Der gelesene Stand weicht vom erwarteten ab. Es wird nichts zurückgesetzt. Den Stand zeigt die Bridge-App."),
        new(ErrorCode.ResponseInvalid, ErrorPhase.Verification, OrderEffect.Possible, BlockScope.Session, NextStep.NoRepeat,
            "Die Ausführung ist beendet, die Antwort aber ungültig. Die Wirkung ist offen. Den Stand zeigt die Bridge-App."),
        new(ErrorCode.PayloadTooLarge, ErrorPhase.Verification, OrderEffect.Settled, BlockScope.None, NextStep.CorrectedRequest,
            "Das Ergebnis ist zu gross. Es wurde nichts gekürzt übertragen. Bitte einen kleineren Umfang anfragen."),
        new(ErrorCode.ResultNotAvailable, ErrorPhase.Retrieval, OrderEffect.NotStated, BlockScope.None, NextStep.NoRepeat,
            "Zu diesem Auftrag ist hier kein Ergebnis abrufbar. Ob er ausgeführt wurde, zeigt nur die Bridge-App."),

        // Measuring a saved file. It is no order, so nothing can be changed or blocked by it.
        new(ErrorCode.MeasurementOff, ErrorPhase.Acceptance, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction,
            "Das Messen ist ausgeschaltet. Bitte in der Bridge-App einen Ordner wählen."),
        new(ErrorCode.MeasurementBusy, ErrorPhase.Acceptance, OrderEffect.None, BlockScope.None, NextStep.NewRequest,
            "Eine andere Messung läuft noch. Diese Messung wurde nicht begonnen."),
        new(ErrorCode.PathNotAllowed, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.CorrectedRequest,
            "Dieser Pfad ist nicht erlaubt. Gemessen werden nur lokale WAV-Dateien im gewählten Ordner, ohne Verknüpfungen."),
        new(ErrorCode.FileUnavailable, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction,
            "Die Datei ist nicht lesbar.")
        {
            Reasons = [ErrorReason.NotFound, ErrorReason.InUse, ErrorReason.NotLocal, ErrorReason.ReadFailed],
        },
        new(ErrorCode.FileUnsupported, ErrorPhase.Execution, OrderEffect.None, BlockScope.None, NextStep.CorrectedRequest,
            "Das Format dieser Datei wird nicht unterstützt.")
        {
            Reasons = [ErrorReason.Container, ErrorReason.Encoding, ErrorReason.SampleRate, ErrorReason.Channels, ErrorReason.Level],
        },
        new(ErrorCode.FileInvalid, ErrorPhase.Execution, OrderEffect.None, BlockScope.None, NextStep.CorrectedRequest,
            "Die Datei ist beschädigt oder unvollständig."),
        new(ErrorCode.MeasurementTimeout, ErrorPhase.Execution, OrderEffect.None, BlockScope.None, NextStep.NewRequest,
            "Die Messung wurde nicht rechtzeitig fertig. Es gibt kein Ergebnis."),
    }.ToDictionary(entry => entry.Code);

    public static IReadOnlyCollection<ErrorEntry> All => Rows.Values;

    public static ErrorEntry Get(ErrorCode code) => Rows[code];
}
