# Lunar privacy and diagnostics

This notice describes what Lunar 1.x does with your data, and it is installed next to the app. It is based on ADR-0009 (logging), ADR-0014 and ADR-0015 (Usage page), ADR-0019 (screen sharing), ADR-0020 (notes), ADR-0021 (brightness), ADR-0022 (recordings), ADR-0023 (Pomodoro and Do Not Disturb), ADR-0025 (update check), ADR-0026 (music in the island), ADR-0028 (screen translation), ADR-0030 (clicks elsewhere), ADR-0031 (full screen), ADR-0032 (the shortcut), ADR-0038 (short notices), ADR-0045 (Windows notifications), ADR-0046 (lyrics), ADR-0049 (the dock) and ADR-0029 (Duplicate mode).

## Summary

- Lunar has **no telemetry** and no upload of your files. Nothing about you or your files leaves your computer.
- Lunar contacts the internet in only four ways:
  - **the update check:** once a day it asks GitHub for the newest Lunar release (on by default, switch in Settings), and downloads it only when you choose Install now;
  - **the Usage page:** off by default; it contacts Anthropic only after you turn it on;
  - **screen translation:** only when you ask for a translation, only with your own Azure key, and only after you allowed it once; only the recognised text is sent, never a picture of the screen;
  - **lyrics:** only while you have the lyrics open, only for a song without lyrics on this PC, and only after you allowed it once; only the title and the artist are sent.
- Lunar writes a small local log of **what happened**, never **what you were doing**.
- Diagnostics (extra detail) are **off** unless you turn them on.
- Your **notes** and **recordings** stay on this PC and are never logged or sent anywhere.
- The island and Lunar's other windows are **kept out of screen sharing, screenshots and recordings** unless you turn that off. **The dock and the tray are visible there**, like the Windows taskbar.
- To close when you click elsewhere and to hide in full-screen apps, Lunar notices **that** a click happened and **how large** a window is and whether it reaches the lower edge. It never reads which app it is, and never your keyboard.
- **Short notices** show the charge of your battery and the **name of a Bluetooth device** for a few seconds when it connects. The name is never saved, logged or sent. Turn notices off in Settings and nothing is listened to.
- **Windows notifications** are read on this PC so the island can show them. What they say is held in memory until it was shown, and is never saved, logged or sent.
- **Glass** on the island, the dock or the tray shows what is behind it. For that Lunar reads **only what the windows behind it show in that strip**, in memory, and never saves, logs or sends it. All glass is off until you choose it.
- A projector in Duplicate mode is a display, not a capture: by default the island **hides itself while the screen is duplicated** (ADR-0029).

## What is logged

Each log line is one structured event with only these fields:

| Field | Meaning |
|---|---|
| Timestamp, level | when it happened; Debug (diagnostics only), Information, Warning, Error |
| Event ID, component, operation | short fixed names such as `app.start.primary`, `App`, `Start` |
| Error code | a category such as `IoFailure`, `Timeout`, `Cancelled` |
| Duration | milliseconds, when relevant (for example uptime at exit) |
| Exception type | the type name only, for example `InvalidOperationException` |
| App version, OS build | version numbers such as `10.0.26300`, to match logs to builds |

There is **no free-text message field and no parameter field** in the logging API, so code cannot add anything else. As a second layer, any event ID, component or operation that is not a short token (letters, digits, `.`, `_`, `-`, at most 64 characters) is replaced by `redacted` before it is written.

## What is never logged

File names and paths, document or image contents, note text, recorded audio, sound levels, microphone names, PDF passwords, Wi-Fi network names (SSIDs) or passwords, Bluetooth device names, media titles, artists, lyrics or listening history, which app sent a notification and what it says, clipboard content, exception messages or stack traces, user names, and window titles of other applications.

## Where and for how long

Files are in `%LocalAppData%\Lunar\Logs\` (`lunar-YYYYMMDD.log`). Storage is bounded:

| Mode | Files kept | File size limit | Total (approximately) |
|---|---|---|---|
| Normal | 7 | 1 MiB | 7 MiB |
| Diagnostics | 7 | 5 MiB | 35 MiB |

A file can exceed its size limit by at most one log line (the size is checked before each write). Older files are deleted automatically. You can delete the whole `Logs` folder at any time; Lunar recreates it. If the folder cannot be written, Lunar keeps working and simply does not log.

## Settings file

Preferences are stored in `%LocalAppData%\Lunar\settings.json` (with `settings.json.bak`, the previous good copy, and `settings.corrupt.json`, the last unusable file, kept so nothing is lost silently). They hold only choices you make: startup, island position, theme and motion, language, a preferred media app id, a conversion output folder, the recordings folder and the chosen microphone's Windows id, the last focus length, the switches for updates, notifications and lyrics, the choices for the dock and the tray with the apps you keep in the dock, and the diagnostics switch. They never hold passwords, Wi-Fi names, document content or media titles or history, and the settings store writes no values or paths to the logs. Deleting the folder resets Lunar to defaults.

## Notes

The Notes page (ADR-0020) stores your notes in `%LocalAppData%\Lunar\notes.json`, separate from the settings, with `notes.json.bak` (the previous good copy) and, if the file is ever damaged, `notes.corrupt.json` (the damaged file, kept whole so nothing is lost silently). Each note holds its text and when it was created and changed; nothing else.

- **Plain text, not encrypted.** The file is protected by your Windows account's file permissions, like the settings. Anyone who can read your account's files (for example another administrator, or a backup of your profile) can read your notes. Do not keep passwords in them.
- **Never sent or logged.** Note text is never sent anywhere and never written to the log: log events about notes carry only fixed names and an error category (for example `notes.save.failed`). Notes are not shown in the tray or in notifications.
- **Limits** keep the file bounded: 100,000 characters per note, 10,000 notes and 20 MB for the file.
- Deleting a note removes it from the file at its next save; **Undo** is offered for a few seconds before that is final in the app.

## Hidden from screen sharing

Lunar asks Windows to leave the island out of screen capture (ADR-0019), and with it the Settings window, the reset notice, the tray menu and Lunar's dialogs. You still see them; screen sharing, screenshots and recordings that use Windows' capture features do not. It is on by default; **Settings → Privacy → Hide the island in screenshots and recordings** turns it off (ADR-0051).

**The dock and the tray are not hidden.** They appear in screen sharing, screenshots and recordings with their menus, the small texts under the pointer and the panels that open from them. Those can show titles of your windows and names of Wi-Fi networks and Bluetooth devices.

Hiding is a privacy convenience, not a security boundary: a phone camera, or software built to ignore this Windows setting, can still see Lunar, and the tray icon (part of the Windows taskbar) stays visible. If Windows refuses, **Settings → Privacy** says that Lunar may be visible, and the log records only an error code.

## Projectors in Duplicate mode (ADR-0029)

A projector or monitor on a cable is a display, not a capture, so the setting above cannot keep Lunar off it. In Duplicate mode Windows shows the same picture on every screen. With **Settings → Privacy → Hide Lunar while the screen is duplicated** on (the default), the island hides itself from every screen while Windows duplicates the screen, and comes back when it stops. To know this, Lunar asks Windows only which outputs show the same desktop picture. It reads no display names or serial numbers, keeps nothing, and logs only that hiding started or ended, or an error code. Windows you open yourself (Settings, the tray menu, a screen translation) still appear on the projector.

## Glass on the island (ADR-0049)

The island is black until you choose **Glass** in **Settings → Appearance → Island material**. Then Lunar reads what the windows behind the island show in that strip, while the island is shown. The picture stays in memory for a moment, is never saved, logged or sent, and nothing in it is recognised. With Windows' **Transparency effects** off, or in High Contrast, the glass is solid and the screen is not read for it.

## Switching parts off

**Settings → Island**, **Dock** and **Tray** each have a switch. A part that is off reads nothing and listens to nothing: no clicks, no media, no notifications, no windows, no screen.

## The dock and its glass (ADR-0049)

The dock is off until you turn it on in **Settings → Dock**, and nothing below happens while it is off.

- **Glass.** To show a soft picture of what is behind it, Lunar reads what the windows behind the dock show in that strip, while the dock is shown. The picture stays in memory for a moment, is never saved, logged or sent, and nothing in it is recognised. Turn off **Transparency effects** in Windows to get a solid dock; then the screen is not read for it at all.
- **Apps.** Lunar asks Windows which windows are open and which app they belong to, to draw them in the dock. Window titles stay in memory. Only the apps you pin are saved, in your settings on this PC. No app and no title is logged.
- **The Windows taskbar** is hidden while the dock is on and comes back when you turn the dock off or close Lunar. To repair an unexpected stop, a small marker, `%LocalAppData%\Lunar\taskbar.marker`, holds only the number Windows gave to the running Lunar and whether the taskbar was set to hide automatically.

## The floating tray (ADR-0049)

The tray is off until you turn it on in **Settings → Tray**, and nothing below happens while it is off or hidden.

- **Glass.** The same as for the dock: what the windows behind the tray show in that strip is read while the tray is shown, and never saved, logged or sent.
- **Clock, volume and battery.** Shown as Windows tells them.
- **Wi-Fi networks.** The names of networks in reach are read only while you have the Wi-Fi panel open, and are forgotten when you close it. They are shown there and never saved, logged or sent. Because networks tell where a PC is, Windows lists them only for apps with location access; Lunar uses it for this list and nothing else. Lunar never asks for, sees or stores a Wi-Fi password: a saved network is joined by Windows, and a new one in Windows' own list.
- **Bluetooth devices.** While the tray is shown, Windows tells Lunar which paired devices are connected, what kind they are and how full their battery is. Names are shown in the tray and never saved, logged or sent. Lunar does not search for devices, pair or connect them.
- **RAM, CPU and GPU.** Lunar asks Windows every two seconds how much is in use in total. Which programs use it is neither shown, saved nor logged.
- **Downloads.** Two bars behind one button, each off until you turn it on. For Chrome, Edge and other Chromium browsers, Lunar reads the list of running downloads that the browser keeps on this PC; that list also holds file names and addresses. Lunar uses the size, whether it is paused and the path of the unfinished file to see how large it is. For Steam, it reads Steam's own log of downloads, and while a download runs the number of bytes that the Steam program has received, which Windows counts for every program. Everything stays in memory while the bar is on; no name and no address is shown, saved, logged or sent, and nothing is changed in the browser or in Steam.

## Clicks, full screen and the shortcut (ADR-0030, ADR-0031, ADR-0032)

- **Clicks elsewhere.** While the island is open, and only then, Windows tells Lunar when a mouse button or a tap goes down and up and where, so it can close when that was outside the island. The position is compared with the island and dropped. It is never kept, counted, logged or sent. Turn off **Settings → Island → Close the island when I click somewhere else** and Lunar does not listen at all.
- **Full-screen apps.** To hide while an app fills the display, Lunar asks Windows for the size, style and display of the window in front, and whether it belongs to the desktop, the taskbar or Lunar. It never reads the window's title, the app's name or its content. Only "hidden" and "shown again" are logged, without which app. The switch is **Settings → Island → Hide the island in full-screen apps**.
- **The shortcut that opens the island.** Lunar asks Windows to be told about that one key combination. It sees no other key you press. The field in Settings that records a new shortcut reads only the keys you press in that field. When it opens this way, it remembers which window you came from, only as Windows' number for it and only until the island closes, to give the keyboard back.

## Recordings (ADR-0022)

- **No microphone is opened** until you press Record, and Windows shows its own microphone sign while Lunar records. If Windows privacy settings block microphones for desktop apps, Lunar says so and never works around it.
- **Where they go:** MP3 files in the folder you choose (normally `Music\Lunar Recordings`). While recording, the sound goes to a hidden part file (`~….lunar-part`) in that folder, renamed to the finished `.mp3` at the end. A part file left by a crash is recovered or left in place, never deleted silently.
- **Never sent or logged.** Audio, the sound levels shown in the island, microphone names and file paths are never sent anywhere and never written to the log; log events carry fixed names and an error category only.
- **Not encrypted.** Recordings are ordinary files protected by your Windows account's permissions.
- **Uninstalling never deletes them**, because they are in your own folder.
- **Consent is yours to get.** Tell people before you record them; in many places recording without consent is against the law.

## Pomodoro and Do Not Disturb (ADR-0023)

During a focus session Lunar turns on Windows Do Not Disturb (alarms only) and afterwards puts back the state it found. To repair an unexpected stop, it keeps a small marker, `%LocalAppData%\Lunar\focus.marker`, holding only the earlier Do Not Disturb setting; it is deleted when the session ends. No notification comes down from the island during a focus session either. The last focus length is saved in the settings. Nothing about sessions is sent anywhere; the log has fixed event names only.

## Windows notifications in the island (ADR-0045)

- **What Lunar reads:** while **Settings → Notices → Show Windows notifications in the island** is on, Lunar reads new notifications through Windows' own interface for this: the app's name and icon, the title and the text. Windows' own permission applies (Windows Settings → Privacy & security → Notifications). Notifications from before Lunar started are not shown.
- **What is kept:** nothing. A notification lives in memory until it was shown, or for at most 5 minutes while it waits. It is never written to disk, logged or sent. Lunar does not remove it from Windows' notification centre.
- **Who can see it:** anyone looking at your screen, as with Windows' own banners. Lunar's windows stay out of screen sharing. Turn off **Show what a notification says** and only the app's name is shown.
- **Windows' own banners** are paused with Do Not Disturb while Lunar runs, and put back when Lunar closes. To repair an unexpected stop, a small marker, `%LocalAppData%\Lunar\banners.marker`, holds only the earlier Do Not Disturb setting. Turn off **Only in Lunar, not in the corner too** and Lunar leaves it alone.

## Lyrics (ADR-0046)

- **This PC first.** When you open the lyrics of a song, Lunar looks for an `.lrc` file, or lyrics inside a music file, in your Music folder. Nothing is sent for that.
- **Then LRCLIB**, a free collection at `lrclib.net`, only if you pressed **Allow** once. Lunar sends the **title and the artist** over HTTPS, and nothing else about you or the song. Like any website, LRCLIB sees your IP address and the time.
- **What is kept:** the lyrics that were found, in `%LocalAppData%\Lunar\lyrics`, at most 500 songs, so a song is asked for only once. If you move the lyrics of a song in time, that is kept there too. The files do not name the song, but their words can show which songs you looked up. **Settings → Privacy → Remove saved lyrics** deletes them.
- **Turning it off:** **Settings → Privacy → Look up lyrics online**. Lyrics already on this PC still work.
- **Logs:** fixed event names and an error category only.

## Update check (ADR-0025)

- **What is sent:** once shortly after Lunar starts and then every 24 hours, one HTTPS request to `api.github.com` asks for the newest release of `rafaelevan-k/lunar`. It carries no account, no identifier and nothing about you, your files or how you use Lunar, only a fixed product name. Like any website, GitHub sees your IP address and the time.
- **When you choose Install now**, Lunar downloads `Lunar.msi` from GitHub's own servers into `%LocalAppData%\Lunar\Updates`. It runs the file only if its size and SHA-256 fingerprint match the release, and deletes it otherwise. The downloaded installer is deleted the next time Lunar starts.
- **Turning it off:** **Settings → Updates → Check for updates**. When it is off, Lunar makes no request to GitHub at all.
- **Logs:** fixed event names only, never an address, a version history or a file path.

## Music in the collapsed island (ADR-0026)

While music or video plays and the island is collapsed, Lunar reads the **level** of what Windows plays (a loopback copy of the default speakers, never the microphone) to move the bars. The sound is reduced to six numbers about 30 times a second and dropped at once; nothing is stored, logged or sent. The reading stops when the island opens, the music pauses or the pill is not on screen. **Settings → Appearance → Show music in the collapsed island** turns it off.

## Screen translation (ADR-0028)

- **When Lunar looks at the screen:** only when you press the shortcut (Ctrl+Alt+T unless you changed it), the Translate button on the System page or Translate screen in the tray menu. It takes one picture of the display you are working on. Lunar's own windows are never in it.
- **Reading the text** happens on this PC, with Windows' own OCR.
- **What is sent:** only the recognised text, over HTTPS, to Microsoft Azure AI Translator at `api.cognitive.microsofttranslator.com`. It goes with your own key, and only after you pressed **Allow** on the one-time question. The picture never leaves the PC. What Microsoft does with the text follows Microsoft's privacy statement (https://privacy.microsoft.com/privacystatement). Microsoft also sees your IP address and the time, like any website.
- **What is kept:** nothing.
  - The picture, the text and the translations live only in memory while the overlay is open.
  - When you close it, the picture is overwritten and the texts are forgotten.
  - **Copy text** puts the translation on the clipboard only when you press it.
- **Your key:** stored only on this PC, encrypted for your Windows account (`%LocalAppData%\Lunar	ranslate-key.dat`). It is never shown again, never logged, and sent only to the translator. **Remove key** deletes it, and so does uninstalling when you choose to delete your data.
- **Turning it off:** **Settings → Screen translation**. When it is off, there is no shortcut, no capture and no request.
- **Logs:** fixed event names, counts and durations only. Never the text, the key or a window title.

## Display brightness

The brightness row (ADR-0021) reads and sets the brightness of the display the island is on, through Windows for a built-in screen and through DDC/CI for an external monitor. It reads no other information from the display, stores nothing and sends nothing; the log records only error codes.

## Diagnostics (opt-in)

Diagnostics add `Debug` events and the larger size limit; they add no new kinds of data. They are off by default. You turn them on in **Settings, Privacy, Detailed diagnostics** (the tray icon's Settings item). The choice is saved with your other preferences and applies from the **next time Lunar starts**, because the log is set up before anything else; the Settings window says so while the saved choice is not yet in use. The environment variable `LUNAR_DIAGNOSTICS=1` (only the exact value `1`) still turns diagnostics on for a run, whatever is saved. At start-up Lunar looks once, read-only, at the saved diagnostics choice in `settings.json` (a file of at most 64 KB; any problem means off); it never repairs or rewrites the file for this.

The Settings window itself stores only the choices listed above, in the same file, and writes nothing to the logs except a code when a save fails. **Reset all settings** returns every choice to its default, which also turns the Usage page off.

Lunar never uploads logs. A way to export logs for support would need its own review and an explicit, reviewable user action.

## Uninstalling

When you uninstall Lunar from Windows Settings, it asks whether to delete your settings, notes and logs too (`%LocalAppData%\Lunar`). Recordings are in your own folder and are never deleted by uninstalling. If you choose **No**, or uninstall silently, they are kept for a later reinstall, and you can delete the folder yourself at any time. Uninstalling always removes Lunar from Start with Windows.

## Not controlled by Lunar

Crash dumps and Windows Error Reporting are controlled by Windows, not by Lunar.

## Temporary conversion files

While a file is being converted, Lunar works in a private temporary folder under `%LocalAppData%\Lunar\Temp\` named only by a random identifier, and writes the finished result to the folder you chose in one step at the end (as a temporary copy that is then renamed, so a result is either missing or complete). The temporary folder holds copies of the results in progress and a short list of the temporary file paths Lunar created in your folder, so they can be removed if Lunar is closed in the middle of a conversion. It is deleted when the conversion ends, and anything left by a crash is deleted the next time Lunar starts. None of this is sent anywhere or written to the log. Your original files are only read, never changed.

## Usage page (opt-in, FE-27/FE-29, ADR-0014 and ADR-0015)

The Usage page (the last page) shows your Claude 5-hour and weekly limits. It is **off until you turn it on** with the switch on that page, which says what it does first.

- **What Lunar reads:** the sign-in that Claude Code keeps on this PC, `%USERPROFILE%\.claude\.credentials.json`, **read-only**. Lunar takes only three fields from it (the access token, when it expires and its permissions), never the refresh token, and it never writes, renames or locks the file, so Claude Code is not disturbed. The token is held in memory for one request and wiped; it is never stored by Lunar, shown, logged or put in settings. Lunar never signs in for you, never renews the token and never contacts Claude's sign-in service. If Claude Code is not signed in, or the sign-in has expired or lacks the permission to read usage, the page says so in plain words and makes **no network request**.
- **What is sent, and where:** once on, Lunar asks Anthropic's usage address (`api.anthropic.com`) over HTTPS for your limits, with that token. A request goes out about every 5 minutes while the island is open and about every 15 minutes while it is closed, with a longer wait after errors; the island opening, or the Refresh button, tries again after a sign-in problem (at most once every 30 seconds). Nothing else is sent: no file, no device or Lunar information beyond what an HTTPS request carries. The address is not documented by Anthropic and may change or refuse a login at any time; the page then says it cannot read the limits.
- **Terms:** Anthropic's terms limit how Claude Code sign-ins may be used outside Claude Code. This feature is a read-only use by the account's own owner, one small request at a time, and is a grey area; it may stop working if Anthropic blocks it.
- **Earlier token:** a token pasted in an earlier version (from `claude setup-token`) can never read usage; Lunar deletes that stored file (`%LocalAppData%\Lunar\usage-token.dat`) once at start-up.
- **What is kept:** the reading is held in memory only to draw the page and to notice a reset; nothing about your usage is written to disk. A reset that happens while Lunar is closed is therefore not announced.
- **Settings:** the switch is saved as `usage.enabled` in `settings.json` (a yes/no only).
- **Logs:** only fixed event names and an error category (for example `usage.login.expired`), never a token, the address's reply or your figures.
