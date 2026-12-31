# B1 / E6 – Gegenseitiger Ausweis der Bridge

**Fassung 3.** Grundlage: Issue 6, Konzept 1.2 §4 / ADR 01–02 (`33df4386d7bb7dfc62d552c23979ff928c68f0c5`), Plan 2.2 §6 und S0b (`db73cf392b25436abcca9ddc6b860baed101d3fc`). Cee hat die Umsetzung ohne Live-Tests freigegeben und um autonomes Arbeiten gebeten. Der Projektthread hat E6–E8 Claude und Codex zur gemeinsamen technischen Klärung zugewiesen; das ist keine Einzelzustimmung Cees zu den technischen Entscheidungen. Diese Notiz allein gibt noch keinen Produktcode frei.

## Ausweis und Transport

Lokaler Ausgabekanal mit OS-Zulassungsprüfung, `SslStream` mit lokal bezogenem Zertifikat-Pin für den Server und ein Einmalticket für den Client. TLS und das Bearer-Prinzip sind etablierte Bausteine; aus RFC 6750 übernehmen wir das Prinzip, ein Bearer-Geheimnis nur an die authentifizierte Gegenstelle über TLS zu senden, nicht das OAuth-/HTTP-Protokoll. Keine eigene Kryptografie und keine Clientschlüssel.[1][20]

1. Die Bridge erwirbt S0b-`ISessionOwnership`, bindet exklusiv `127.0.0.1:7730`, richtet Schlüssel und Zertifikat ein und öffnet dann den lokalen Ausgabekanal. Dieser ist **kein Netzlistener** und nimmt keine Aufträge an. Keine Wildcards, kein LAN, kein IPv6, kein Ausweichport und keine Änderung an Firewall, Rechten oder Port 7720. Scheitert die sichere Einrichtung des Ausgabekanals, schliesst die Bridge den Listener und gibt den Besitz frei.
2. Der Adapter öffnet TCP, sendet dort zunächst nichts und bezieht über den lokalen Kanal den Pin (SHA-256 über das DER-Blattzertifikat) und ein mit `RandomNumberGenerator` erzeugtes zufälliges 256-Bit-Ticket. Die Bridge gibt das Ticket nur nach OS-Prüfung des Clients aus. Der Adapter verwendet Pin und Ticket erst nach eigener OS-Prüfung der Bridge. Keine Vertrauensquelle aus TCP, Datei oder Cache.
3. Voller TLS-Handshake auf demselben TCP-Socket mit exakt gepinntem Zertifikat; kein TOFU, System-Trust-Fallback, Resumption, 0-RTT, Renegotiation oder Klartext.
   Nur TLS 1.2/1.3; mit RSA für 1.2 ausschliesslich `TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256` oder `TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384` (RFC 9325 §4.2.1).[19]
   macOS nutzt serverseitig 1.2, da der neue 1.3-Pfad in .NET 10 dort clientseitig ist.[3]
   Beide Seiten prüfen Protokoll und tatsächlich ausgehandelte Suite vor Anwendungsdaten; unbekannt oder nicht zugelassen bedeutet schliessen.[21][36]
4. Erst nach erfolgreicher TLS-Prüfung sendet der Adapter das Ticket. Die Bridge entfernt ein bekanntes Ticket beim ersten Vorzeigen atomar, auch wenn die Einlösung danach abgelehnt wird. Abgelaufene, falsche, fremde oder schon verbrauchte Tickets lassen niemanden zu. Gültigkeit monoton und höchstens ein Versuchsbudget, Anzahl offener Tickets begrenzt. Jede neue Verbindung braucht einen neuen Ausweis. Nach der Einlösung folgen S0b-Versionsabgleich, frische Verbindungskennung und erst dann Aufträge. TLS belegt den Server-Schlüsselbesitz; die Ticket-Einlösung bindet die OS-Zulassung an den TLS-Stream, nicht zwei Handles an dieselbe PID.[1][20]

## Ablage und Bedrohungsgrenze

Tickets nur im Speicher; Puffer nach Gebrauch soweit möglich leeren. Keine Geheimnisse in Logs, Fehlern, MCP-Antworten, Umgebung oder Kommandozeile. Der Bridge-Schlüssel allein lässt keinen Client zu. Die Bridge erzeugt je Start nach exklusiver Bindung einen neuen Schlüssel:

- **Windows:** benannter, nicht exportierbarer CNG-Schlüssel für Schannel; kein PFX auf der Platte. Einen eigenen Rest gleichen Namens erst nach der Bindung ersetzen, Schlüssel beim regulären Ende löschen. Die DACL über `NCRYPT_SECURITY_DESCR_PROPERTY` soweit mit Schannel vereinbar auf den vorgesehenen Zugriff einschränken; der Windows-Runner belegt die Provider-/Schannel-Kombination.[21][41]
- **macOS:** nicht exportierbares importiertes Schlüsselmaterial; beim PKCS#12-Import ohne `PersistKeySet` und ohne `Exportable` verwendet .NET einen eigenen temporären Keychain im Temp-Verzeichnis mit zufälligem, danach verworfenem Passwort. Kein PFX auf der Platte, kein dauerhafter Eintrag im Benutzer-Keychain. Die temporäre Ressource beim regulären Ende freigeben. Das Passwort eines Absturzrests wird nicht vorgehalten; der nächste Start hat in jedem Fall einen neuen Pin.[22][42][43]

Die Bridge hält den TCP-Port während ihrer Laufzeit exklusiv. Das relevante Restfenster bei kompromittiertem Serverschlüssel liegt zwischen Pin-Ausgabe und abgeschlossenem TLS: Endet die Bridge in diesem Fenster und übernimmt ein anderes Programm den Port, könnte es sich mit dem gestohlenen Schlüssel noch unter dem zuvor bezogenen Pin ausweisen. Weitere Grenzen: kein Schutz gegen Schadcode im zugelassenen Benutzer-/Sitzungskontext, kompromittierte Endpunkte, Administrator/Root, absichtliche Weitergabe eines Tickets oder Handles durch einen zugelassenen Prozess oder lokale Blockade. Kein verlässlicher Ausweis einzelner Programme; PID, Pfad, Verbindungs-ID und MCP-Clientname verleihen keine zusätzlichen Rechte. B1 schafft keine Zugriffsstufen.

## Betriebssystemnachweis

Loopback begrenzt die Erreichbarkeit, belegt aber weder Benutzer noch Sitzung noch Prozess des Gegenübers. Die TCP-Tabelle dokumentiert eine Bind-PID und keinen verbindungsgebundenen Sicherheitskontext.[4] XPC würde native Build-/Lieferintegration ausserhalb der vorgesehenen Pfade brauchen. mTLS mit flüchtigen Clientschlüsseln passt nicht zur Schannel-/Keychain-Unterstützung; die Bridge ist hier die einzige Seite mit Schlüsselmaterial.[21][22]

### Windows: zwei lokale Named Pipes, kein PID-Nachweis

Auf beiden Seiten: gleicher Benutzer-SID, gleiche `TokenLogonSid`, mindestens Medium Integrity, kein AppContainer und kein eingeschränktes Token. Nicht die Terminal-Session-ID oder `AuthenticationId` als Ersatz verwenden; UAC kann verknüpfte Logon-Sessions erzeugen. Abweichung oder fehlender Nachweis bedeutet Ablehnung; kein Elevation-Zwang.[7][16][23]

Beide Pipes sind lokale, exklusive erste Instanzen (Instanzzahl 1) mit `PIPE_REJECT_REMOTE_CLIENTS`.[25][30]
DACL auf die Logon-SID mit `NETWORK`-Deny, minimale Clientrechte ohne `FILE_CREATE_PIPE_INSTANCE` (kein generisches `FILE_GENERIC_WRITE`), Medium-Label mit `NO_READ_UP` und `NO_WRITE_UP`.[8][18]
Die feste Bridge-Pipe enthält die Logon-SID im Namen und bleibt bis zum Ende offen: `Disconnect` pro Client, keine Freigabe des Namens zwischen Clients. Begrenzte Nachrichtengrössen und Zeiten; bei „Pipe busy“ nur innerhalb der 3-s-Gesamtfrist weiter versuchen.

1. Der Adapter erstellt als Server eine Rück-Pipe mit 128 Bit Zufall im Namen. Er öffnet die Bridge-Pipe als Client ausdrücklich mit `Identification` und sendet den Rück-Pipe-Namen als begrenzte, nicht geheime Anfrage.[26][31]
2. Die Bridge liest die Anfrage und prüft im `RunAsClient`-Callback das Thread-Token der letzten gelesenen Nachricht. Nur nach erfolgreicher Prüfung öffnet sie die Rück-Pipe, ebenfalls als `Identification`-Client und ausschliesslich mit einem lokalen Namen im eigenen festen Format. Die Bridge schreibt den öffentlichen Pin auf die Rück-Pipe.[13][26]
3. Der Adapter liest den Pin am Serverende der Rück-Pipe, prüft ebenfalls per `RunAsClient` das zur Nachricht gehörige Thread-Token und übernimmt den Pin nur bei Erfolg. Die Bridge sendet das Ticket auf der ursprünglichen Bridge-Pipe an genau die Verbindung, deren Client sie geprüft hat. Der Adapter nutzt es nur bei erfolgreichem Rücknachweis für dieselbe Anfrage. Ein Prozess mit Integritätsstufe unter Medium, der den festen Namen vorab belegt, erhält nur den nicht geheimen Rück-Pipe-Namen; das Medium-Label schützt das Lesen und Schreiben auf der Rück-Pipe.[8][13]

`Identification` verlangt kein `SeImpersonatePrivilege`.[13] Im Callback nur den Thread-Sicherheitskontext abfragen: `OpenThreadToken` mit `OpenAsSelf=TRUE`, damit die Abfrage auf Identification-Stufe möglich ist.[40] Kein Rückfall auf das eigene Prozess-Token; fehlendes Thread-Token (auch `null` bei `WindowsIdentity.GetCurrent(ifImpersonating: true)`) ablehnen. Keine sonstigen privilegierten Operationen unter dem Thread-Token. Kein `GetNamedPipeServerProcessId`, kein `OpenProcess`, keine PID-Korrelation.

### macOS: Unix-Domain-Socket, Kernel-UID plus BSM-Audit-Sitzung

Ausgabe über einen lokalen `AF_UNIX`-Stream in `~/Library/Application Support/WaveLabMCP/b1/` (nicht in App-Containern oder App-Gruppen, nicht unter `$TMPDIR` oder `/tmp`). Privates Verzeichnis `0700`; Eigentümer, Typ und Modus prüfen, keine Symlinks; alten Socket erst nach Besitznahme entfernen. Passt der effektive Pfad nicht in `sun_path`, startet die Bridge nicht; kein Ausweichpfad.[27]

Beide Richtungen verlangen dieselbe effektive UID wie der eigene Prozess und dieselbe gültige, nicht-default BSM-Audit-Sitzung. Die durch `getpeereid` gelieferten, beim Verbindungsaufbau erfassten Peer-Credentials tragen die harte UID-Grenze. Es gibt kein Windows-MIC-Pendant in diesem Entwurf. Die eigene Audit-Sitzung kommt aus `getaudit_addr`, die des Peers aus `LOCAL_PEERTOKEN` via `Socket.GetRawSocketOption` und `audit_token_to_asid` (`libbsm`). Fehler, fehlende, abweichende oder inkonsistente Daten bedeuten Ablehnung.[9][27][29]

Die Bridge liest erst eine begrenzte Anfrage, dann das Peer-Token; unmittelbar vor der Ticketausgabe liest sie es erneut und verlangt vollständige Gleichheit. Der Adapter liest die Antwort, prüft das Peer-Token danach und erneut unmittelbar vor der Übernahme von Pin und Ticket. Der geprüfte XNU-Stand ermittelt `LOCAL_PEERTOKEN` über `last_pid`, `proc_find` und `TASK_AUDIT_TOKEN`. Das ist kein unveränderlicher, beim Connect erfasster Sitzungsnachweis. Die Doppelprüfung fängt beobachtete Änderungen ab, schafft aber keine harte zweite Grenze: Handle-Weitergabe und PID-Wiederverwendung lassen bei Schadcode mit derselben UID einen Rest. Andere Benutzer bleiben durch die verbindungsgebundene UID ausgeschlossen. Der normale Fall einer falschen Anmeldesitzung wird abgelehnt und ist in GB mit einer echten zweiten Sitzung zu belegen.[9][27][39]

**Sandbox-Abnahme unverändert.** Sperrt das Profil den Ausgabekanal, gibt es kein Ticket; ein Profil, das den Pfad erlaubt, ist aus UID und Audit-Sitzung nicht als Sandbox erkennbar. Kein `sandbox_check`, keine private Sandbox-API oder Entitlement-Ausweitung. B1 prüft den simulierten verweigerten Zugriff (`client_not_authorized`, kein Ticket); GB wiederholt die Abnahme je unterstütztem realem Host. Erhält der sandboxed Client dort ein Ticket, ist das ein NO-GO für diesen Host, keine Ausnahme.[11]

## Fehlervertrag und Nachweise

| Feststellung vor dem ersten Auftrag | `ConnectionFinding` → Fehlercode |
|---|---|
| Definitiv kein TCP-Listener | `NoListener` → `bridge_not_running` |
| TCP-Zertifikat weicht ab; ein einmalig neu bezogener, geprüfter Pin passt weiterhin nicht zum gezeigten Zertifikat | `ForeignListener` → `port_in_use` |
| TCP-Zertifikat weicht ab; der neu bezogene Pin passt | `ClosedEarly` → `disconnected`; schliessen, nächster Versuch nach S0b |
| TCP steht, Ausgabe fehlt oder antwortet beim Nachholen nicht bis zur Frist; frühes Ende oder ungültige Antwort ohne positiven Fremdnachweis | `SilentUntilDeadline`, `ClosedEarly`, `InvalidReply` → `disconnected` |
| Lokaler Zugang ausdrücklich verweigert oder Ausweis/Ticket explizit abgelehnt | `CredentialRejected` → `client_not_authorized` |
| Ausgewiesen, aber andere Bridge-Protokollversion | `VersionMismatch` → `protocol_mismatch` |

Pin bei Zertifikatsabweichung genau einmal aus dem geprüften lokalen Kanal nachholen, innerhalb derselben 3-s-Frist. Den abgelehnten TLS-Stream nie wiederverwenden; beim Nachholen kein neues Ticket verwenden. Fehlende Ausgabe allein ist kein Beleg für einen fremden Listener. Der Adapter erkennt eine nicht ausgewiesene Gegenstelle nie als Bridge an und sendet ihr weder Geheimnisse noch Aufträge. Die **Bridge** meldet eine exklusive Bindekollision nach Besitznahme als `port_in_use`, auch wenn der Inhaber aus einer anderen Sitzung kommt. `session_in_use` ist der getrennte S2b-Besitzfall. Nach gesendetem Auftrag ohne zuordenbare Antwort bleibt `outcome_unknown`; nie erneut senden.

Je Reihe fünf Versuche höchstens (sofort, dann 0,5 / 1 / 2 / 4 s), höchstens 3 s je Versuch einschliesslich Prüfung und Pin-Nachholen; Fortsetzung nach S0b. `port_in_use` und `client_not_authorized` beenden die Reihe (`AfterUserAction`). Eine neue Reihe erst auf ausdrückliche Anforderung, nie parallel; erste Nutzung erst im eigenen Slice zur wechselnden Werkzeugliste vor S3. Das ist ein Entscheid des Projektthreads, keine gesonderte Zustimmung Cees.

**Plattformcode:** Laufzeitweiche und schmale Win32-/Darwin-Interop unter `src/Transport/Identity/` bei `net10.0` ohne `-windows`; Linux lehnt reale OS-Zulassung geschlossen ab. Übrige Logik und Tests bleiben in den erlaubten Transport-Pfaden. Kein Paket, keine Projekt-/Lockänderung und kein Eingriff in Gate, Workflow oder Sonar. Falls ein Paket nachweislich nötig wird, nur mit Begründung und eigenem genehmigtem Vorab-PR.

**Runner (B1):** Tests zuerst. Fake-Uhr, Besitzattrappe und simulierte native Fehler für die Entscheidungsfälle, echte IPC-/TLS-Positivfälle auf Windows und macOS, insbesondere Zwei-Pipe-Ablauf und CNG/Schannel unter Windows sowie Audit-Token und temporärer Keychain auf macOS. Socketliste, abgelaufene/falsche/wiederverwendete Tickets, Pin-Wechsel/Fremdlistener und Geheimnisfreiheit der Ausgaben belegen. Exakter Linux-/macOS-/Windows-Nachweis mit zusammengeführter Abdeckung: 100 % Zeilen und Bedingungen ohne Ausschlüsse, 0 Sonar-Hinweise; echte Plattformpfade laufen auf den jeweiligen Runnern. Fakes belegen Entscheidungen, nicht die OS-Grenze.

**GB:** Echte zweite Anmeldesitzung, Windows-UAC-Positivfall mit Medium/High und passender Logon-SID, echte Ablehnung der unzulässigen Kontexte und Sandbox-Abnahme je Host. Keine Rechteausweitung bei abweichendem Token oder fehlendem Beleg. In B1 keine Live-Tests und kein Start von WaveLab.

## Sources

[1] https://www.rfc-editor.org/rfc/rfc9846.txt — RFC 9846: TLS 1.3
    > "This message is used to provide explicit proof that an endpoint possesses the private key corresponding to its certificate."
[3] https://raw.githubusercontent.com/dotnet/docs/main/docs/core/whats-new/dotnet-10/libraries.md — Microsoft: .NET 10, TLS auf macOS
    > "macOS only, client-side in this release."
[4] https://learn.microsoft.com/en-us/windows/win32/api/tcpmib/ns-tcpmib-mib_tcprow_owner_pid — Microsoft: MIB_TCPROW_OWNER_PID
    > "The PID of the process that issued a context bind for this TCP connection."
[7] https://learn.microsoft.com/en-us/windows/win32/api/winnt/ne-winnt-token_information_class — Microsoft: TOKEN_INFORMATION_CLASS
    > "TokenIntegrityLevel, TokenUIAccess, TokenMandatoryPolicy, TokenLogonSid, TokenIsAppContainer"
[8] https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-system_mandatory_label_ace — Microsoft: Mandatory Label und NO_READ_UP
    > "A principal with a lower mandatory level than the object cannot read the object."
[9] https://developer.apple.com/library/archive/documentation/System/Conceptual/ManPages_iPhoneOS/man3/getpeereid.3.html — Apple: getpeereid(3)
    > "the effective user and group IDs of the peer connected to a UNIX-domain socket."
[11] https://developer.apple.com/documentation/xcode/configuring-the-macos-app-sandbox — Apple: macOS App Sandbox
    > "restricting access to the file system, network connections, and more."
[13] https://learn.microsoft.com/en-us/windows/win32/api/namedpipeapi/nf-namedpipeapi-impersonatenamedpipeclient — Microsoft: ImpersonateNamedPipeClient
    > "security context of the last message read from the pipe"
[16] https://learn.microsoft.com/en-us/windows/win32/api/securitybaseapi/nf-securitybaseapi-istokenrestricted — Microsoft: IsTokenRestricted
    > "the token contains a list of restricting SIDs"
[18] https://learn.microsoft.com/en-us/windows/win32/ipc/named-pipe-security-and-access-rights — Microsoft: Named Pipe ACL und Logon-SID
    > "use the logon SID on the DACL for the pipe."
[19] https://www.rfc-editor.org/rfc/rfc9325.txt — RFC 9325: TLS-Empfehlungen
    > "the use of TLS 1.2 is as safe as the use of TLS 1.3."
[20] https://www.rfc-editor.org/rfc/rfc6750.txt — RFC 6750: Bearer-Token
    > "TLS is mandatory to implement and use with this specification"
[21] https://learn.microsoft.com/en-us/dotnet/core/extensions/sslstream-troubleshooting — Microsoft: Schannel und flüchtige Schlüssel
    > "when attempting to use certificates with ephemeral keys."
[22] https://learn.microsoft.com/en-us/dotnet/standard/security/cross-platform-cryptography — Microsoft: Private Schlüssel auf macOS
    > "macOS can't load certificate private keys without a keychain object, which requires writing to disk."
[23] https://learn.microsoft.com/en-us/troubleshoot/windows-client/networking/mapped-drives-not-available-from-elevated-command — Microsoft: verknüpfte UAC-Anmeldesitzungen
    > "When UAC is enabled, the system creates two logon sessions at user logon."
[25] https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-createnamedpipea — Microsoft: CreateNamedPipe, Lokalität und erste Instanz
    > "Connections from remote clients are automatically rejected."
[26] https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfilew — Microsoft: CreateFile, SQOS
    > "Impersonates a client at the Identification impersonation level."
[27] https://raw.githubusercontent.com/apple-oss-distributions/xnu/main/bsd/sys/un.h — Apple XNU: Unix-Socket-Optionen
    > "retrieve peer audit token"
[29] https://raw.githubusercontent.com/apple-oss-distributions/xnu/main/bsd/security/audit/audit_syscalls.c — Apple XNU: Berechtigung von getaudit_addr
    > "scred = current_cached_proc_cred(p); return getaudit_addr_internal"
[30] https://raw.githubusercontent.com/dotnet/runtime/release/10.0/src/libraries/System.IO.Pipes/src/System/IO/Pipes/NamedPipeServerStream.Windows.cs — .NET 10: NamedPipeServerStream Windows
    > "maxNumberOfServerInstances == 1 ? Interop.Kernel32.FileOperations.FILE_FLAG_FIRST_PIPE_INSTANCE : 0"
[31] https://raw.githubusercontent.com/dotnet/runtime/release/10.0/src/libraries/System.IO.Pipes/src/System/IO/Pipes/NamedPipeClientStream.Windows.cs — .NET 10: NamedPipeClientStream Windows
    > "if (_impersonationLevel != TokenImpersonationLevel.None)"
[36] https://raw.githubusercontent.com/dotnet/runtime/release/10.0/src/libraries/System.Net.Security/src/System/Net/Security/SslConnectionInfo.OSX.cs — .NET 10: macOS Cipher-Auswertung
    > "osStatus = Interop.AppleCrypto.SslGetCipherSuite(sslContext, out cipherSuite);"
[39] https://raw.githubusercontent.com/apple-oss-distributions/xnu/f6217f891ac0bb64f3d375211650a4c1ff8ca1ea/bsd/kern/uipc_usrreq.c — Apple XNU f6217f89: LOCAL_PEERTOKEN liest last_pid
    > "peerpid = peerso->last_pid; p = proc_find(peerpid);"
[40] https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-openthreadtoken — Microsoft: OpenThreadToken mit OpenAsSelf
    > "the caller of this function to open the access token of a specified thread when the caller is impersonating a token at"
[41] https://learn.microsoft.com/en-us/windows/win32/seccng/key-storage-property-identifiers — Microsoft: CNG Key Storage Property Identifiers
    > "This property only applies to persistent keys."
[42] https://raw.githubusercontent.com/dotnet/runtime/release/10.0/src/libraries/Common/src/Interop/OSX/System.Security.Cryptography.Native.Apple/Interop.Keychain.macOS.cs — .NET 10: Temporärer Keychain
    > "Use a random password so that if a keychain is abandoned it isn't recoverable."
[43] https://raw.githubusercontent.com/dotnet/runtime/release/10.0/src/libraries/System.Security.Cryptography/src/System/Security/Cryptography/X509Certificates/X509CertificateLoader.macOS.cs — .NET 10: PKCS#12-Import auf macOS
    > "SafeKeychainHandle keychain = persist ? Interop.AppleCrypto.SecKeychainCopyDefault() : Interop.AppleCrypto.CreateTemporaryKeychain();"
