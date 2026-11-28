# cIRC

Ein moderner, erweiterbarer IRC-Client in C# / .NET 10 mit Avalonia als
Desktop-Oberfläche. cIRC implementiert den IRCv3-Funktionsumfang
(Capability-Aushandlung, SASL, Message-Tags, Batch, labeled-response,
chathistory, monitor, …) und bringt eine leistungsfähige Lua-Scripting-Engine
mit, die **beliebig viele Skripte gleichzeitig** laden kann und fast jede
Funktion des Clients steuern kann.

Veröffentlicht unter der [MIT-Lizenz](LICENSE).

---

## Inhaltsverzeichnis

- [Funktionen](#funktionen)
- [Architektur](#architektur)
- [Erstellen und Ausführen](#erstellen-und-ausführen)
- [Konfiguration](#konfiguration)
- [Scripting mit Lua](#scripting-mit-lua)
  - [Skripte laden und entladen](#skripte-laden-und-entladen)
  - [Skript-Metadaten](#skript-metadaten)
  - [Ereignisse](#ereignisse)
  - [Die `irc`-API](#die-irc-api)
  - [Befehle, Timer und persistente Einstellungen](#befehle-timer-und-persistente-einstellungen)
  - [Beispielskripte](#beispielskripte)
- [Dokumentationsübersicht](#dokumentationsübersicht)

---

## Funktionen

- **IRCv3.2-fähig** – CAP LS 302-Aushandlung, SASL (PLAIN, SCRAM-SHA-256/512,
  EXTERNAL über Client-Zertifikate), Message-Tags, Batch, labeled-response,
  chathistory, monitor, STS, invite-notify, away-notify, account-notify,
  chghost, setname, userhost-in-names, extended-join und mehr.
- **Mehrere Netzwerke** – gleichzeitige Verbindungen zu mehreren Servern, jeweils
  mit eigener Auto-Join-Liste, Perform-Befehlen, Monitor-Liste und Identität.
- **Sichere Übertragung** – TLS mit Zertifikatsprüfung, Client-Zertifikate und
  optionaler SOCKS/HTTP-Proxy.
- **Eingebauter Ident-Server** – beantwortet Ident-Abfragen für NAT-Verbindungen.
- **Reicher Chat** – Farben, Fett/Kursiv/Unterstrichen, Emoji-Shortcodes, CTCP
  (VERSION/PING/TIME/…), Tipp-Indikatoren, Reaktionen und Verlaufsnachrichten.
- **Logging** – Chat-Protokolle pro Kanal und pro Netzwerk.
- **Ignore-Liste** – filtert anhand von Maske + Flags mit Netzwerk-Gültigkeitsbereich.
- **Lokalisierung** – UI-Texte über JSON-Lokalisierer; zur Laufzeit mit `/lang`
  umschaltbar.
- **Lua-Scripting** – eine sandboxed MoonSharp-Engine, die die gesamte Client-API
  freigibt: Hooks für jedes Protokoll-Ereignis, eigene Slash-Befehle, wiederkehrende
  Timer und persistente Key/Value-Einstellungen. Es können beliebig viele Skripte
  gleichzeitig geladen werden, jeweils in einem eigenen, isolierten Zustand.

---

## Architektur

```
cIRC.Core            Protokoll, Statusverfolgung, Netzwerk, Konfiguration,
│                    Lokalisierung, Logging, Scripting-Verträge, Module.
├── Client           IrcClient (Transport + IRCv3), IrcHub (Koordinator),
│                    CommandProcessor (Benutzereingabe), IgnoreList.
├── Scripting        IScriptHost / IScriptEngine-Verträge, ScriptEvent,
│                    ScriptCommandContext, LoadedScript-Metadaten.
├── Capabilities     CapabilitySet, BatchTracker, StsPolicy.
├── Sasl             Mechanismus-Auswahl + PLAIN/SCRAM/EXTERNAL.
├── Net              IrcConnection, IdentServer, ProxyConnector,
│                    IrcTextEncoding, CertificateTools.
├── State            IrcSessionState, IrcChannel, IrcUser.
├── Formatting       IrcFormatting (mIRC-Steuerzeichen), Ctcp.
└── Text             Emoji-Shortcode-/Darstellungs-Helfer.

cIRC.Scripting.Lua  MoonSharp-basierte Implementierung von IScriptEngine.

cIRC.Desktop        Avalonia-Oberfläche: Fenster, View-Modelle, Controls,
│                    der Skript-Editor und der Lokalisierer.
└── Views / ViewModels

cIRC.Core.Tests     xUnit-Tests für Formatierung, Capabilities, SASL, die
                    Lua-Engine und die IRC-Nachrichtenverarbeitung.
```

`IrcHub` ist der zentrale Koordinator. Er besitzt jeden `IrcClient`, die
Scripting-Engines, die Module, den Befehlsprozessor und die Konfiguration. Die
Oberfläche kommuniziert mit dem Hub statt mit einzelnen Clients, wodurch
Scripting-Host und Frontend entkoppelt bleiben.

---

## Erstellen und Ausführen

Voraussetzung: das .NET 10 SDK.

```bash
# alles wiederherstellen und erstellen
dotnet build

# den Desktop-Client starten
dotnet run --project src/cIRC.Desktop

# die Tests ausführen
dotnet test
```

Ein eigenständiges Build für die Verteilung erzeugt man mit
`dotnet publish src/cIRC.Desktop -c Release`. Vorgebaute Pakete für Linux (x64),
macOS (arm64/x64) und Windows landen unter `src/cIRC.Desktop/bin/Release/`.

---

## Konfiguration

Die Einstellungen liegen in `configuration.json` (wird beim ersten Start erzeugt)
im Datenverzeichnis. Wichtige Punkte im Abschnitt `scripting`:

```json
{
  "scripting": {
    "enabled": true,
    "allowRawSend": true,
    "scriptDirectory": "",
    "autoLoad": [ "sample.lua", "modtools.lua", "connutils.lua", "antiidle.lua" ]
  }
}
```

- `enabled` – Hauptschalter für das Scripting-Subsystem.
- `allowRawSend` – erlaubt Skripten das Senden roher Protokollzeilen über `irc.send`.
- `scriptDirectory` – Ordner mit den Skripten. Wenn leer, wird ein `scripts`-
  Unterverzeichnis des Datenverzeichnisses verwendet.
- `autoLoad` – Dateinamen (relativ zum Skriptordner), die beim Start geladen werden.

Skripte aus `autoLoad` werden in Reihenfolge geladen; jedes erhält seinen eigenen
Lua-Zustand, sodass sie sich niemals gegenseitig beeinflussen.

---

## Scripting mit Lua

cIRC bettet [MoonSharp](https://www.moonsharp.org/) ein, einen verwalteten
Lua-5.2-Interpreter. Skripte laufen in einer Sandbox ohne Zugriff auf das
Dateisystem oder `require` und können nur über die globale `irc`-Tabelle mit dem
Host kommunizieren.

### Skripte laden und entladen

Aus dem Eingabefeld:

```
/script load sample.lua      # ein Skript laden (oder neu laden)
/script unload sample.lua    # ein Skript entladen und seine Befehle entfernen
/script reload sample.lua    # ein Skript neu laden
/script                     # alle geladenen Skripte auflisten
```

Man kann Skripte auch in den unter **Einstellungen → Scripting** angezeigten
Skriptordner ablegen und ihren Dateinamen zu `autoLoad` hinzufügen.

### Skript-Metadaten

Am Anfang eines Skripts können einige optionale Felder deklariert werden:

```lua
_NAME = "sample"
_VERSION = "2.0"
_AUTHOR = "cIRC"
_DESCRIPTION = "Demonstrates the full cIRC Lua API surface."
```

Sie werden von `/script` und im Skript-Editor angezeigt. Fehlt `_NAME`, wird der
Dateiname (ohne Erweiterung) verwendet.

### Ereignisse

Einen Handler registriert man mit `irc.On(eventName, function(event) … end)`. Der
Handler erhält eine Tabelle, die das Ereignis beschreibt. Bei Chat-Ereignissen
kann `event.cancelled = true` gesetzt werden, um die Zeile vor der Oberfläche zu
verbergen, oder `event.text` (message/notice/action/input) neu zugewiesen werden,
um sie umzuschreiben.

| Ereignis | Felder | Hinweis |
| --- | --- | --- |
| `message` | `network, target, nick, mask, text, self, private, account, msgid` | eine PRIVMSG |
| `notice` | wie `message` | eine NOTICE |
| `action` | wie `message` | eine CTCP ACTION (`/me`) |
| `ctcp` | `network, sender, target, channel, command, arguments, reply` | jede CTCP-Anfrage oder -Antwort |
| `join` | `network, channel, nick, mask, self` | |
| `part` | `network, channel, nick, reason, self` | |
| `quit` | `network, nick, reason, netsplit` | |
| `kick` | `network, channel, nick, actor, reason, self` | |
| `nick` | `network, old, new, self` | |
| `mode` | `network, target, nick, modes` | `nick` ist der Auslöser |
| `topic` | `network, channel, topic, nick` | `nick` setzte sie |
| `invite` | `network, channel, nick, target` | `nick` lud ein, `target` ist der Eingeladene |
| `raw_in` / `raw_out` | `network, line` | jede rohe Protokollzeile |
| `connect` | `network, message` | |
| `registered` | `network, nick` | nach dem Welcome-Burst |
| `disconnect` | `network, message` | |
| `capabilities` | `network, action, capabilities` | CAP LS/LIST/ACK/NEW/DEL |
| `sasl` | `network, mechanism, success, message` | |
| `monitor` | `network, nicks, online` | MONITOR online/offline |
| `input` | `network, target, text` | eingegebene Zeile vor dem Senden |
| `tick` | – | ca. zweimal pro Sekunde |
| `unload` | – | das Skript wird entfernt |

### Die `irc`-API

Alle Funktionen erwarten `network` als erstes Argument. Ein `nil` oder leeres
Netzwerk wählt die aktive/registrierte Verbindung.

**Ausgabe**
| Funktion | Beschreibung |
| --- | --- |
| `irc.print(network, target, text)` | eine Zeile in ein Fenster schreiben |
| `irc.log(text)` | in das Diagnose-Protokoll schreiben |
| `irc.send(network, rawLine)` | eine rohe Protokollzeile senden (benötigt `allowRawSend`) |
| `irc.sendMessage(network, target, text)` | eine PRIVMSG senden |
| `irc.sendNotice(network, target, text)` | eine NOTICE senden |
| `irc.sendAction(network, target, text)` | eine CTCP ACTION (`/me`) senden |
| `irc.ctcp(network, target, command, args?)` | eine CTCP-Anfrage senden |

**Kanal- und Benutzeroperationen**
| Funktion | Beschreibung |
| --- | --- |
| `irc.join(network, channel, key?)` | einem Kanal beitreten |
| `irc.part(network, channel, reason?)` | einen Kanal verlassen |
| `irc.nick(network, newNick)` | den eigenen Nicknamen ändern |
| `irc.topic(network, channel, text?)` | das Thema setzen (ohne Text: anfragen) |
| `irc.kick(network, channel, nick, reason?)` | einen Benutzer kicken |
| `irc.invite(network, nick, channel)` | einen Benutzer einladen |
| `irc.mode(network, target, modes, ...args)` | einen Kanal- oder Benutzermodus setzen |
| `irc.away(network, message?)` | sich als away markieren (leere Nachricht = zurück) |
| `irc.whois(network, nick)` | einen WHOIS absetzen |

**Verbindungslebenszyklus**
| Funktion | Beschreibung |
| --- | --- |
| `irc.quit(network, message?)` | das Netzwerk verlassen |
| `irc.disconnect(network, message?)` | trennen ohne Quit |
| `irc.reconnect(network, message?)` | Verbindung trennen und neu aufbauen, Kanäle bleiben erhalten |

**Introspektion**
| Funktion | Liefert |
| --- | --- |
| `irc.clients()` | eine Tabelle mit Netzwerknamen |
| `irc.channels(network)` | eine Tabelle mit Kanalnamen, in denen man ist |
| `irc.mynick(network)` | den eigenen aktuellen Nicknamen |
| `irc.isConnected(network)` | `true` wenn verbunden |
| `irc.version` | die cIRC-Versionszeichenfolge |
| `irc.getSetting(key)` | einen persistenten String oder `nil` |
| `irc.setSetting(key, value)` | einen String speichern (Wert weglassen = löschen) |
| `irc.strip(text)` | IRC-Farb-/Stil-Steuerzeichen entfernen |

**Textformatierung** (mIRC-Steuerzeichen)
| Funktion | Beschreibung |
| --- | --- |
| `irc.bold(text)` | Text in Fett-Codes einschließen |
| `irc.italic(text)` | Text in Kursiv-Codes einschließen |
| `irc.underline(text)` | Text in Unterstrich-Codes einschließen |
| `irc.color(text, fg, bg?)` | Text in Farbcodes einschließen (0–98) |

**Registrierung**
| Funktion | Beschreibung |
| --- | --- |
| `irc.On(eventName, handler)` | einen Event-Hook registrieren |
| `irc.RegisterCommand(name, description, handler)` | einen `/name`-Slash-Befehl hinzufügen |
| `irc.SetTimer(seconds, handler)` | `handler` alle `seconds` ausführen (0 = einmalig) |

### Befehle, Timer und persistente Einstellungen

Ein über `irc.RegisterCommand` registrierter Befehl wird mit einer Tabelle
aufgerufen, die `command`, `arguments`, `network` und `target` enthält.
Registrierte Befehle werden von `/help` aufgelistet und automatisch entfernt,
wenn das Skript entladen wird.

Timer rufen ihren Handler beim Host-Tick auf (etwa alle 500 ms prüft der Host,
ob ein Timer fällig ist). Ein Timer mit Intervall `0` wird einmalig beim nächsten
Tick ausgeführt und danach verworfen.

`irc.getSetting` / `irc.setSetting` lesen und schreiben den `extensions`-Block
der Konfigurationsdatei, sodass Werte einen Neustart überleben.

### Beispielskripte

Das Verzeichnis `samples/` enthält sofort ladbare Beispiele, die gemeinsam die
gesamte API abdecken:

- `sample.lua` – die „Küchenwang"-Demo: jeder Event-Hook, mehrere Befehle, ein
  Timer und persistente Einstellungen.
- `modtools.lua` – Moderation: `/kick`, `/ban`, `/unban`, `/invite`, `/topic`,
  `/op` plus farbige Join/Part-Banner.
- `connutils.lua` – Verbindungshelfer: `/note` (Notice), `/ctcptime`,
  `/reconnect`, `/disconnect`, `/quitnet`, `/raw`.
- `antiidle.lua` – ein wiederkehrender Timer, der die Verbindung mit CTCP-PINGs
  am Leben hält; konfigurierbares Intervall über eine Einstellung.

---

## Dokumentationsübersicht

- Englisch: [`docs/SCRIPTING.md`](docs/SCRIPTING.md)
- Deutsch: [`docs/SCRIPTING.de.md`](docs/SCRIPTING.de.md)
