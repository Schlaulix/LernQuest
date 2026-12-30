# LernQuest

Windows-App für Schülerinnen und Schüler, die gern Videospiele spielen. Während du spielst, erscheinen ab und zu kleine Lernkarten am Bildschirmrand. Du beantwortest sie mit einer Taste, ohne das Spiel zu verlassen und ohne Zeitlimit.

## Was die App kann

- **Pop-ups im Spiel:** in zufälligen Abständen (Standard: 3 bis 15 Minuten), Antwort mit F6 bis F9, weiter mit F10. Tasten und Abstände sind einstellbar.
- **Unterlagen einlesen:** PDF, Word, PowerPoint und Textdateien vom PC, aus synchronisierten Teams-Ordnern oder aus OneNote (Desktop-App).
- **Lernplan mit KI:** findet Themen, plant die Lerntage und schreibt Karten. Jede Frage wird gegen deine Unterlagen geprüft.
- **Heute oder alles:** nur die Themen, die laut Lernplan dran sind, oder den ganzen Stoff gemischt.
- **Lernplan anpassen:** Themen umbenennen, gewichten oder löschen, mehrere Karten auf einmal auswählen, löschen oder verschieben.
- **Eigene Karten:** auch ohne KI, mit Text oder Bildausschnitt aus den Unterlagen.
- **Schule:** Fächer, Prüfungskalender und Noten für Österreich und Deutschland.
- **Stundenplan aus WebUntis:** über deinen Kalender-Link (iCal), nur lesend und ohne Passwort.
- **Dranbleiben:** Erinnerungen vor Prüfungen, Statistik, Autostart und Symbol neben der Uhr.
- **Aussehen:** hell, dunkel oder wie Windows. Pop-ups erscheinen auf dem Bildschirm, den du gerade benutzt.

## Starten

Du brauchst Windows und das [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```powershell
dotnet run --project LernQuest.App
```

Das X am Fenster schickt LernQuest nur neben die Uhr. Ganz beenden kannst du es dort mit Rechtsklick → „Beenden“.

## KI einrichten

Beim Lernplan auf „KI ändern“ klicken und einen Anbieter wählen:

| Anbieter | Kosten | Wohin geht der Text? |
|---|---|---|
| Lokale KI über [Ollama](https://ollama.com) | gratis, ohne Key | bleibt auf deinem PC |
| [OpenRouter](https://openrouter.ai) | gratis mit Tageslimit oder bezahlt | OpenRouter und der Anbieter des Modells |
| Claude | eigener API-Key | Anthropic |
| ChatGPT | eigener API-Key | OpenAI |

Kostenlose Anbieter bei OpenRouter können Texte speichern oder damit trainieren. Nimm dort keine persönlichen Unterlagen. API-Keys werden verschlüsselt auf deinem PC gespeichert. Die KI liest nur Text, keine Zeichnungen oder Handschrift.

## WebUntis verbinden

1. WebUntis im Browser öffnen, links unten auf das eigene Profil klicken, dann „Freigaben“ → „Kalender publizieren“ → „Standard“ und den Link kopieren. Fehlt der Punkt, hat die Schule ihn wohl nicht freigeschaltet.
2. In LernQuest unter „Einstellungen“ → „WebUntis“ einfügen.

Der Link ist geheim wie ein Passwort. LernQuest speichert ihn und den Stundenplan verschlüsselt für dein Windows-Konto, verbindet sich nur per HTTPS mit `webuntis.com` und schickt nichts davon an die KI. „Trennen und löschen“ entfernt beides vom PC.

Der Lernstand liegt in `%APPDATA%\LernQuest`.

## Tests

```powershell
dotnet test LernQuest.Tests
dotnet test LernQuest.UiTests
```

## Stand

Frühe Version. In echten Spielen im Vollbildmodus ist das Pop-up noch nicht getestet.
