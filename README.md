# TonWahl

Am Handy auswählen, welches Gerät Ton auf dem Bluetooth-Kopfhörer (JBL Tune 255NC) abspielen darf: Handy, PC oder Laptop.

## Einrichten

1. Unter **Releases** `TonWahl.apk` am Handy installieren und öffnen. Dort steht ein 16-stelliger Code.
2. `TonWahl.exe` am PC starten, Administratorabfrage bestätigen, Code eingeben, **Für alle Benutzer installieren**.
3. Schritt 2 am Laptop wiederholen, mit demselben Code.

Der Kopfhörer muss mit jedem Gerät schon einmal gekoppelt sein. Am Computer kann Windows vor der unbekannten Datei warnen: **Weitere Informationen → Trotzdem ausführen**.

## Verhalten

- **Computer gesperrt:** TonWahl trennt den Kopfhörer und trennt ihn erneut, falls er sich wieder verbindet. Lautsprecher werden stummgeschaltet (in der App abschaltbar).
- **Computer erlaubt:** Stummschaltung weg, Kopfhörer wird verbunden.
- **Handy gesperrt:** Medien-Apps werden pausiert. Anrufe und Wecker bleiben frei.
- **Alle Benutzer:** Das Programm startet bei jeder Windows-Anmeldung, egal welches Konto. Ohne Internet gilt der letzte Stand.
- Entfernen: Windows-Einstellungen → Apps → Installierte Apps → TonWahl.

## Technik

Handy und Computer tauschen Nachrichten über [ntfy.sh](https://ntfy.sh) und als Ausweichserver ntfy.adminforge.de aus, Ende-zu-Ende verschlüsselt (AES-256 + HMAC, Schlüssel aus dem Code). Es funktioniert daher auch in verschiedenen WLANs. GitHub Actions baut APK und EXE bei jedem Push. Der APK-Signaturschlüssel liegt im Repo: APKs nur aus diesem Repo installieren.
