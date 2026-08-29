# cIRC Lua-Scripting-Referenz

Dieses Dokument ist die vollständige Referenz zum Schreiben von Skripten für
cIRC. Es setzt Lua-Kenntnisse voraus; als Begleitung eignen sich die
[MoonSharp-Dokumentation](https://www.moonsharp.org/) sowie jedes Lua-5.2-Tutorial.

- [Überblick](#überblick)
- [Der Skript-Editor](#der-skript-editor)
- [Mehrere Skripte](#mehrere-skripte)
- [Das Host-Objekt `irc`](#das-host-objekt-irc)
- [Event-Hooks](#event-hooks)
- [Abbrechen und Umschreiben](#abbrechen-und-umschreiben)
- [Befehle](#befehle)
- [Timer](#timer)
- [Persistente Einstellungen](#persistente-einstellungen)
- [Textformatierung](#textformatierung)
- [Sicherheitsmodell](#sicherheitsmodell)
- [Fehlerbehandlung](#fehlerbehandlung)
- [Durchgearbeitetes Beispiel](#durchgearbeitetes-beispiel)

---

## Überblick

Ein Skript ist eine Lua-5.2-Quelldatei. Beim Laden wird es einmalig in einer
eigenen, isolierten `Script`-Instanz (MoonSharp) ausgeführt. Zwischen Skripten
wird nichts geteilt – außer der über die globale `irc`-Tabelle freigegebenen
Host-API. Das zweimalige Laden derselben Datei lädt sie neu; zuvor werden die
alten Hooks, Befehle und Timer verworfen.

Jedes Skript kann oben optionale Metadaten deklarieren:

```lua
_NAME = "greeter"
_VERSION = "1.0.0"
_AUTHOR = "du"
_DESCRIPTION = "Begrüßt Personen beim Betreten."
```

Die Metadaten werden von `/script` und im Skript-Editor angezeigt. `Load` schreibt
den ersten Fehler nach `LoadedScript.LastError` und der Hub protokolliert ihn; bei
einem Fehlschlag wird das Skript nicht zur geladenen Liste hinzugefügt.

---

## Der Skript-Editor

cIRC enthält einen eigenen Skript-Editor (über das Hauptfenster oder die
Scripting-Einstellungen erreichbar). Er ist ein vollwertiger Editor für Lua-Skripte
mit einer Menüleiste:

- **Datei** – Neu, Öffnen, Speichern, Speichern unter, *In Client laden* (Ctrl+R)
  und Beenden.
- **Bearbeiten** – Rückgängig, Wiederholen, Ausschneiden, Kopieren, Einfügen,
  Alles auswählen.
- **Einfügen** – fertige Schnipsel einfügen: Event-Hooks (`irc.On`), Befehle
  (`irc.RegisterCommand`), Timer (`irc.SetTimer`), `sendMessage`, `print`/`log`,
  Farb-/Fett-Wrapper und ein vollständiges Skript-Grundgerüst.
- **Skripte** – die Liste geladener Skripte aktualisieren und den Skriptordner
  öffnen.
- **Hilfe** – diese Dokumentation öffnen oder das Über-Fenster anzeigen.

Der Editor kommuniziert direkt mit dem laufenden Client: *In Client laden* speichert
die Datei und lädt sie (oder neu) über die Scripting-Engine, sodass man ein Skript
bearbeiten, laden und testen kann, ohne den Editor zu verlassen. Ein Seitenpanel
listet jedes geladene Skript mit den Buttons **Edit**, **Reload** und **Unload**;
die Statusleiste zeigt die aktuelle Datei, die Cursorposition (`Zeile x, Spalte y`)
und ob Scripting aktiviert ist.

Die `Tab`-Taste fügt ein Tabulator-Zeichen ein, sodass man Lua-Code natürlich
einrücken kann.

Der Editor hat zusätzlich einen zweiten Reiter, **Aliases**, in dem man
Befehls-Aliasse verwaltet (`Name` → `Command`, mit `$1..$9`, `$*`, `$channel`,
`$nick` und `$network` als Platzhalter). Einträge hinzufügen, bearbeiten und
entfernen und dann **Aliasse speichern** drücken; die Änderungen werden in die
Konfiguration geschrieben und wirken sich ab der nächsten Eingabezeile sofort aus.

## Mehrere Skripte

cIRC kann beliebig viele Skripte gleichzeitig ausführen. Jedes Skript:

- hat seinen eigenen Lua-Zustand, seine eigenen Globals und Up-Values;
- kann eigene Event-Hooks, Befehle und Timer registrieren;
- wird unabhängig entladen, wobei nur *seine* Hooks, Befehle und Timer entfernt
  werden.

Wenn ein Ereignis ausgelöst wird, leitet der Hub es an jede Engine weiter, und
jede Engine ruft **alle** für diesen Ereignisnamen registrierten Hooks auf. Setzt
ein Hook `event.cancelled = true`, wird das Ereignis für die Oberfläche (bei
Chat-/Input-Ereignissen) abgebrochen – andere Hooks laufen dennoch. Das bedeutet,
zwei Skripte können ein `message` gemeinsam beobachten, wobei eines den Text
umschreibt und das andere ihn protokolliert.

Befehlsnamen müssen über alle Skripte hinweg eindeutig sein. Ein Befehl mit einem
bereits vorhandenen Namen überschreibt die vorherige Registrierung (der letzte
Schreiber gewinnt). Die `/help`-Auflistung zeigt alle Skript- und Modulbefehle.

---

## Das Host-Objekt `irc`

`irc` ist eine Tabelle. Funktionen, die auf einem Netzwerk agieren, erwarten den
Netzwerknamen als erstes Argument. `nil` oder `""` bedeutet „das aktive
Netzwerk" (der registrierte Client bzw. der erste Client, falls keiner aktiv ist).

### Ausgabe

```lua
irc.print(network, target, text)        -- eine Zeile in ein Fenster schreiben
irc.log(text)                          -- in das Diagnose-Protokoll schreiben
irc.send(network, rawLine)             -- rohe Zeile senden (benötigt allowRawSend)
irc.sendMessage(network, target, text) -- PRIVMSG
irc.sendNotice(network, target, text)  -- NOTICE
irc.sendAction(network, target, text)  -- CTCP ACTION (/me)
irc.ctcp(network, target, cmd, args?)  -- CTCP-Anfrage
```

### Kanal- und Benutzeroperationen

```lua
irc.join(network, channel, key?)
irc.part(network, channel, reason?)
irc.nick(network, newNick)
irc.topic(network, channel, text?)      -- ohne Text => aktuelles Thema anfragen
irc.kick(network, channel, nick, reason?)
irc.invite(network, nick, channel)
irc.mode(network, target, modes, ...args)
irc.away(network, message?)             -- leere Nachricht => zurück
irc.whois(network, nick)
```

### Verbindungslebenszyklus

```lua
irc.quit(network, message?)
irc.disconnect(network, message?)
irc.reconnect(network, message?)
```

### Introspektion

```lua
irc.clients()                  -- Tabelle mit Netzwerknamen
irc.channels(network)          -- Tabelle mit beigetretenen Kanalnamen
irc.mynick(network)            -- aktueller Nickname
irc.isConnected(network)       -- boolean
irc.version                   -- cIRC-Versionszeichenfolge
irc.getSetting(key)            -- String oder nil
irc.setSetting(key, value)     -- Wert weglassen = löschen
irc.strip(text)               -- Farb-/Stil-Codes entfernen
```

### Textformatierung

```lua
irc.bold(text)
irc.italic(text)
irc.underline(text)
irc.color(text, fg, bg?)      -- fg/bg sind Palettenindizes 0-98
```

---

## Event-Hooks

```lua
irc.On("message", function(e)
    if e.text == "ping" then
        irc.sendMessage(e.network, e.target, "pong")
    end
end)
```

Die Ereignistabelle enthält immer `name` sowie die im README dokumentierten
Felder. Bei Chat-Ereignissen (`message`, `notice`, `action`, `input`) kann man
zusätzlich verändern:

- `e.cancelled` – auf `true` setzen, um die Zeile zu unterdrücken.
- `e.text` – eine neue Zeichenfolge zuweisen, um sie für jedes Fenster umzuschreiben.

Beispiel – jeden Erwähnung des eigenen Nicks hervorheben und Bot-Spam verbergen:

```lua
irc.On("message", function(e)
    if e.nick == "annoyingbot" then
        e.cancelled = true
        return
    end
    local me = irc.mynick(e.network)
    if e.text:lower():find(me:lower(), 1, true) then
        irc.print(e.network, e.target, irc.bold("Highlight: ") .. e.nick .. ": " .. e.text)
    end
end)
```

Die vollständige Ereignisliste (mit Feldern) steht in der Tabelle *Ereignisse* im
README.

---

## Abbrechen und Umschreiben

Das `input`-Ereignis ist besonders: Es wird für eine in das Eingabefeld getippte
Zeile *vor* dem Senden ausgelöst. Ein Abbrechen verhindert, dass die Nachricht
gesendet wird; das Zuweisen von `e.text` schreibt um, was gesendet wird:

```lua
irc.On("input", function(e)
    if e.text == "brb" then
        irc.away(e.network, "Bin gleich zurück")
        e.cancelled = true   -- "brb" nicht als Nachricht senden
    elseif e.text:sub(1,1) == "!" then
        e.text = e.text:sub(2)  -- führendes "!"-Escape entfernen
    end
end)
```

---

## Befehle

```lua
irc.RegisterCommand("hello", "Jemanden grüßen: /hello <name>", function(c)
    local who = c.arguments ~= "" and c.arguments or "world"
    irc.sendMessage(c.network, c.target, "Hallo, " .. who .. "!")
end)
```

Die Handlertabelle `c` enthält:

- `c.command` – der eingegebene Befehlsname.
- `c.arguments` – alles nach dem Befehlsnamen.
- `c.network` – das aktive Netzwerk des Fensters.
- `c.target` – der Kanal oder Nick des aktiven Fensters (kann `nil` sein).

Befehle werden automatisch entfernt, wenn das besitzende Skript entladen wird.

---

## Timer

```lua
-- einmalig beim nächsten Tick ausführen
irc.SetTimer(0, function()
    irc.log("geladen um " .. os.date("%H:%M:%S"))
end)

-- alle 10 Minuten ausführen
irc.SetTimer(600, function()
    for _, net in ipairs(irc.clients()) do
        if irc.isConnected(net) then
            irc.send(net, "PING :" .. os.time())
        end
    end
end)
```

Timer werden beim Host-Tick geprüft (etwa alle 500 ms). Ein Timer mit Intervall
`0` wird einmalig ausgeführt und dann entfernt; ein positives Intervall plant sich
selbst neu.

---

## Persistente Einstellungen

`irc.getSetting` / `irc.setSetting` lesen und schreiben die `extensions`-Map in
der Konfigurationsdatei, sodass Werte Neustarts überleben.

```lua
local count = tonumber(irc.getSetting("mycounter") or "0") + 1
irc.setSetting("mycounter", tostring(count))
```

`irc.getSetting` liefert `nil`, wenn der Schlüssel fehlt; in Lua verwendet man
`or "default"`.

---

## Textformatierung

`irc.color(text, fg, bg)` schließt Text in mIRC-Farbkodes ein. Die Indizes folgen
der Standard-98-Farben-Palette von mIRC (0–98; 99 setzt zurück). Kombinieren mit
den Stil-Helfern für Betonung:

```lua
irc.print(nil, nil, irc.color("Fehler:", 4) .. " " .. irc.bold("Zugriff verweigert"))
irc.print(nil, nil, irc.color("OK", 3) .. " verbunden")
```

`irc.strip(text)` entfernt alle Steuerzeichen – praktisch vor dem Vergleichen oder
Protokollieren.

---

## Sicherheitsmodell

Skripte laufen in einer MoonSharp-Sandbox:

- Datei- und OS-Zugriff (`io`, `os` außer `date`/`time`, `require`, `dofile`,
  `loadfile`) ist deaktiviert.
- Jedes Skript ist isoliert; ein Skript kann nicht die Globals eines anderen lesen.
- `irc.send` (rohe Zeilen) ist hinter dem Konfigurationsflag `allowRawSend`
  abgesichert.
- Skripte kommunizieren nur über die `irc`-Tabelle mit dem Client.

Behandle Skripte aus nicht vertrauenswürdigen Quellen wie jedes andere Plugin.

---

## Fehlerbehandlung

Wirft ein Hook eine Ausnahme, wird der Fehler in `LoadedScript.LastError`
gespeichert, in das Diagnosefenster protokolliert, und die übrigen Skripte/Hooks
laufen weiter. Ein Skript, das beim *Laden* fehlschlägt, wird nicht zur geladenen
Liste hinzugefügt.

Fehler lassen sich mit `/script` (das Skripte und deren letzten Fehler auflistet)
oder über das Diagnose-Protokoll einsehen.

---

## Durchgearbeitetes Beispiel

Ein kleiner „Welcome-Bot", der Neuankömmlinge begrüßt, auf einen Befehl
antwortet und jede Minute Kanalaktivität protokolliert:

```lua
_NAME = "welcomebot"
_VERSION = "1.0"
_AUTHOR = "du"
_DESCRIPTION = "Begrüßt Joins und antwortet auf /welcome."

irc.On("join", function(e)
    if e.self then return end
    irc.sendMessage(e.network, e.channel,
        "Hallo " .. e.nick .. "! Willkommen in " .. e.channel .. ".")
end)

irc.RegisterCommand("welcome", "Welcome-Bot umschalten: /welcome", function(c)
    local on = irc.getSetting("welcomebot.on") ~= "false"
    irc.setSetting("welcomebot.on", on and "false" or "true")
    irc.print(c.network, c.target, "Welcome-Bot " .. (on and "deaktiviert" or "aktiviert"))
end)

irc.SetTimer(60, function()
    irc.log("welcomebot aktiv auf " .. #irc.clients() .. " Netzwerk(en)")
end)
```

Lade es mit `/script load welcomebot.lua` (nach dem Speichern in den Skriptordner)
und probiere `/welcome` in einem beliebigen Fenster aus.
