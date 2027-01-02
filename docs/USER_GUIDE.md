# Lunar user guide

Lunar is a small "island" at the top of your screen, with a pair of eyes. Click it to open quick controls:
- your sound, screen brightness, Wi-Fi and Bluetooth;
- what is playing;
- a Pomodoro focus timer that turns on Do Not Disturb;
- a file converter;
- notes and a voice recorder;
- optionally, your Claude usage limits.

It can also show a **dock** in place of the Windows taskbar and a small **tray** in a corner of the screen (see 8b and 8c). Both are off until you turn them on.

The island stays out of screen sharing, screenshots and recordings: you see it, the people you share your screen with do not (see 2). The dock and the tray are part of the picture, like the Windows taskbar.

It works on your PC only. It has no account and no telemetry. Once a day it asks GitHub whether a newer Lunar was released, and it never installs one unless you choose **Install now** (see 1).

Version 1.2.x · Windows 11 x64.

---

## 1. Install, start and remove

**Install.** Run `Lunar.msi`. It installs for your Windows account only and does not ask for administrator rights. The program goes to `%LocalAppData%\Programs\Lunar`, and a **Lunar** shortcut is added to the Start menu. The installer has no wizard: it shows a short progress bar and closes by itself when it is done. That is the installation finishing, not a failure.

> The installer is not signed yet. Windows SmartScreen may show "Windows protected your PC". Choose **More info**, then **Run anyway**, if you got the file from a source you trust.

**Start.** Open **Lunar** from the Start menu. The island appears at the top centre of your main display, and a Lunar icon appears in the notification area (system tray). Only one Lunar runs at a time.

**Start with Windows.** This is off by default. Turn it on in **Settings** or from the tray menu (**Start with Windows**). Windows' own **Task Manager → Startup apps** can switch it off as well; Lunar shows whatever Windows has.

**Update.** When a newer Lunar is released, a small notice appears at the bottom right: **Install now** downloads it, checks that the file is exactly the one released, closes Lunar, installs the update and starts Lunar again. **Later** asks again the next day. The notice waits while a focus session or a recording is running. The same choice is in **Settings → Updates**, where **Check for updates** can also be turned off. You can still update by hand: exit Lunar, then run the newer `Lunar.msi` (there is no need to remove the old version first). Either way your settings, notes, recordings and Start with Windows choice are kept.

> Lunar 1.0.5 and older have no update notice: install 1.0.6 by hand once.

**Remove.** Go to **Windows Settings → Apps → Installed apps → Lunar → Uninstall**. Lunar asks whether to also delete your settings, notes and logs. Choose **No** to keep them for a later reinstall. Your recordings are in your own folder (normally `Music\Lunar Recordings`) and are never deleted by uninstalling. Lunar also removes itself from Start with Windows.

## 2. The island

The first time Lunar starts on a PC, a small window introduces it in three steps: how to open and close the island, what it shows, and how it looks. **Skip** ends it at any time, and it does not come back by itself. **Settings → General → Show the introduction** opens it again. If you update Lunar, it does not open by itself.

| What you do | What happens |
|---|---|
| Click the eyes | The island opens. Click the line at its top to close it |
| Click anywhere else | Closes the open island after a moment (see below) |
| **Ctrl+Alt+L** | Opens the island with the keyboard ready, from any app. Press it again to close the island and go back to that app |
| **Esc** | Closes the open island |
| Tray icon → **Open** | Opens the island with the keyboard ready |
| **← / →**, or the arrows and dots at the sides and bottom | Moves between the pages: **System**, **Media**, **Pomodoro**, **File converter**, **Notes**, **Usage** |
| Drag a page sideways with the mouse | Moves to the next or previous page (dragging a slider never changes the page) |
| Tray icon → **Exit** | Closes Lunar completely |

**Only the dock or the tray?** **Settings → Island → Show the island** turns the island off. It is then gone with everything it does: its shortcut, media, recorder, focus timer, converter and notifications. Notes and a running recording are saved first; a running conversion stops. Lunar then uses less memory and processor time. The Lunar icon in the notification area stays, so you can always open Settings or exit.

While closed, the eyes blink and look around. You can turn that off (see Settings).

**Your pages.** **Settings → Island → Pages** lists the six pages. Move a page up or down, or switch it off to leave it out. At least one page stays. A hidden page keeps working: a running Pomodoro or a conversion goes on.

**When the eyes are shown** is your choice in **Settings → Appearance**:
- **While closed** (the default): the open island shows a short soft line at the top instead. Click the line to close the island.
- **Always:** the eyes stay above the open pages.
- **Never:** the closed island is plain black until something runs. A click still opens it.

**The shortcut.** You can choose other keys, or turn it off, in **Settings → Island**: click the field and press the new keys. **Esc** keeps the old ones. Keys that Lunar already uses do their own job instead of being recorded. If another app or Lunar's own screen translation already uses the keys, Settings says so. On keyboards where **AltGr** types a letter with L, choose other keys: Windows treats AltGr as Ctrl+Alt.

**Closing on a click elsewhere.** The island closes 0.3 seconds after you click or tap in another app, on the desktop or on the taskbar.
- It stays open while you drag a file to it, while files are being added or a folder window is open, and while a recording needs it.
- A note you are writing is saved first.
- To convert a file from Explorer, drag it straight onto the **closed** island (see [File converter](#file-converter)). Clicking Explorer closes an open island.
- Windows does not tell Lunar about clicks while a program running as administrator is in front, so the island then stays open.
- **Settings → Island → Close the island when I click somewhere else** turns this off.

### Full-screen apps

While an app fills the display the island is on (a film, a game, a slide show, a browser after F11), the island hides, so it covers nothing. It comes back when you leave full screen.
- An ordinary maximized window does not hide it.
- Recordings, the focus timer and music keep going, and Lunar's own pop-ups wait.
- **Ctrl+Alt+L** or the tray's **Open** still opens the island on top. It hides again when you close it.
- **Settings → Island → Hide the island in full-screen apps** turns this off.

### Short notices

The closed island tells you about small events for about 2.5 seconds, then goes back to what it showed:
- the charger is connected, with the charge;
- the battery falls to 20% and to 10%, once each until you charge again;
- a Bluetooth device connects (headphones, speakers, controllers; not low-energy mice and keyboards);
- a conversion finished or failed while the island was closed.

A click on a notice opens the page it belongs to. Nothing is shown over an open island, a recording or a screen translation, in full-screen apps or while the screen is duplicated.
- **Settings → Notices → Short notices in the island** turns them off.
- **Also for volume and brightness** adds those two. It is off at first, because Windows shows its own bar for them.

### Windows notifications

While Lunar runs, a new Windows notification comes down from the island instead of appearing in the corner. This works for every app that uses Windows notifications, WhatsApp included.
- The closed island opens by itself for about 5 seconds, shows the app, the title and the text, and closes again. It never takes the keyboard from what you are doing.
- When several arrive together, they drop in one after the other, about 3 seconds each.
- Rest the mouse on it to keep it open. Click it to open the app it came from.
- While you use the island, they wait and come down after you close it. They wait for at most 5 minutes.
- Nothing is shown during a focus session, while you have Do Not Disturb on yourself, in full-screen apps or while the screen is duplicated.
- Everything stays in Windows' notification centre (Win+N). Buttons such as Reply are only there or in the app.

To keep Windows from showing the same thing twice, Lunar turns on **Do Not Disturb** while it runs and puts it back when it closes. You will see the bell in the taskbar change. If Lunar is ended by force, it is repaired the next time Lunar starts. **Settings → Notices** has the switches: the notifications themselves, the banners in the corner, and whether the text is shown.

### While recording, translating, focusing or playing music

While the island is closed it shows what is running instead of the eyes:
- **Recording:** Pause and Stop at the left, red sound lines in the middle, the recorded time at the right. The island is a little wider. Pause and Stop work without opening the island; a click on the lines opens the recording card.
- **Focus session:** the time left in the middle. While paused, the time is dimmed with a pause symbol. A click opens the focus card.
- **Screen translation running:** "Translating…" with a Cancel button.
- **Music or video playing:** the track's picture at the left and sound bars at the right that move with what you hear. The bars take a colour from the picture. When you pause, the bars go flat and the eyes come back after 3 seconds. A click opens the music card. **Settings → Appearance → Show music in the collapsed island** turns this off.

**The small card.** A click on music, a focus session or a recording opens a small card with only that activity and its buttons:
- The grid button at the bottom right (**All pages**), or **←** / **→**, turns the card into the whole island, on the page of that activity.
- The card closes like the island: click the line or the eyes at its top, click anywhere else, or press **Esc**. It also closes when the activity ends.
- **Ctrl+Alt+L** and the tray's **Open** always open the whole island.
- **Settings → Island → Show a small card when I click a running activity** turns the card off. A click then opens the page at once.

**The colour of the music.** While something plays, the open island takes the main colour of its picture, darkened so that everything stays readable. The closed island stays black. **Settings → Appearance → Colour the open island like the music** turns this off.

**Two at once.** When two activities run, the second one is a small circle to the right of the island: the track's picture, a ring that empties as the focus session passes, or the translation symbol. Click the circle to open that activity. A third activity is not shown.

Order when several run: recording, then translation, then the focus session, then music. When the focus time is over, the eyes come back and smile.

### Island style: Pill or Notch

**Settings → Appearance → Island style**:
- **Pill** (the default) is the floating, fully rounded island at the distance you chose from the top of the screen. A thin line around it takes a colour from what is running.
- **Notch** sits against the top edge of the screen: wider and flatter than the Pill (230 by 32), flat on top with small curved shoulders and rounded at the bottom.
  - Open, it is a wide panel hanging from the edge, with the pages as small tabs along its top instead of arrows and dots.
  - Music makes the closed Notch a little wider: the picture at one end, the bars at the other.

**Settings → Appearance → Island material** makes either style **glass** instead of black: what is behind the island shows through, softly. A slider sets how transparent it is. Glass turns solid by itself when Windows' transparency effects are off or High Contrast is on.

With the black material both styles are pure black in the dark and the light theme. The light theme changes Lunar's other windows, such as Settings. In Windows High Contrast the island uses your Windows colours.

Switching applies at once. If the island is open it closes first. A recording or focus session keeps running. In Notch the distance-from-top setting does not apply, and it comes back when you switch to Pill.

### Hidden from screen sharing

The island stays on **your** screen but is left out of screen sharing (Teams, Zoom, Meet in a browser), screenshots (Snipping Tool, Print Screen) and screen recordings. This covers the island open or closed on every page, the Settings window, the reset notice, the tray menu and Lunar's dialogs. It is on by default; **Settings → Privacy → Hide the island in screenshots and recordings** turns it off.

**The dock and the tray are always in the picture**, as the Windows taskbar is. So are their menus, the small texts under the pointer and the panels that open from them. They can show titles of windows and names of Wi-Fi networks and Bluetooth devices, so close them before you share your screen if nobody should read those.

Good to know:
- While it is on, you cannot take a screenshot of the island yourself either. Turn it off for a moment when you need one.
- It keeps Lunar out of images that Windows' capture features make. A phone camera, or a tool built to ignore this Windows setting, can still see it.
- The tray icon belongs to the Windows taskbar, so it stays visible in a shared screen.
- If Windows refuses to hide it, **Settings → Privacy** says that Lunar may be visible.

### Projectors and second displays (Duplicate mode)

A projector or monitor on a cable (HDMI, DisplayPort, USB-C) is not screen sharing. It is a second display, so the protection above does not apply to it. In **Duplicate** mode (Win+P → Duplicate), Windows shows exactly the same picture on both screens and cannot leave one window off one of them.

So, by default, **Lunar hides the island while the screen is duplicated**. It then disappears from your own screen too:
- The island comes back by itself, closed, when you switch to **Extend** or unplug the projector.
- While it is hidden, recordings, the focus timer and music keep going.
- Lunar's own pop-ups (the reset notice and the update prompt) wait until the island is back.
- The tray icon's hover text says "Lunar is hidden while the screen is duplicated". The tray's **Open** does not bring it back.
- Windows you open yourself (Settings, the tray menu, a screen translation) still appear, on the projector too.
- If Windows cannot say how the screens are set up, the island stays visible.

**To keep Lunar for yourself while presenting:** use **Extend** (Win+P → Extend), choose your laptop screen in **Settings → Island**, and show your presentation on the projector. The switch is in **Settings → Privacy → Hide Lunar while the screen is duplicated**. Turn it off if you duplicate to a desk monitor and want the island there.

## 3. System page

- **Clock:** the date and time in your Windows region format.
- **Volume:** drag the slider or press mute. The slider follows changes made elsewhere, such as your keyboard's volume keys. If no sound device is available, the page says so.
- **Brightness** (under volume): drag the slider to change the brightness of the display the island is on. It follows changes made elsewhere, such as your keyboard's brightness keys or Windows quick settings.
  - A laptop's own screen works through Windows.
  - An external monitor works only if it supports DDC/CI (many do, some docks and adapters do not). Its changes made with the monitor's own buttons appear within a few seconds while the page is open.
  - If the brightness cannot be changed from Lunar, the row says so; **Settings** opens Windows' display settings.
- **Wi-Fi and Bluetooth:** show whether they are on, off or unavailable. Where Windows allows it, a switch turns them on or off. Where Windows or the driver does not allow it, Lunar says why and offers a button that opens the right page in Windows Settings. Lunar never shows Wi-Fi network names.

## 4. Media page

The Media page shows what a media app is playing: the title, the artist, the app and the artwork when the app shares them. It works with apps that report to Windows' media controls, such as Spotify, Media Player and most browsers.

- **Play/pause, previous and next** appear only when that app supports them.
- **Seek:** drag the position bar and release. The bar is disabled for live streams and for apps that do not allow seeking, with a short reason.
- **Several apps:** when more than one app is playing, you can switch between them.
- **Nothing playing:** the page says so. If Windows cannot be read, it shows the reason and a **Retry** button.

### Lyrics

The lyrics button shows the words of the song, whichever app plays it. Spotify and Apple Music do not share their lyrics with other apps, so Lunar finds them itself:
1. First on this PC: an `.lrc` file, or the lyrics inside a music file, in your **Music** folder.
2. Otherwise in LRCLIB (lrclib.net), a free collection. Lunar asks you once before it does this, and sends only the title and the artist.

What was found is kept on this PC, so the next time no internet is needed.
- The line that is sung is bright and in the middle. Click a line to go there, if the app allows seeking.
- **Lyrics too early or too late for one song?** Press the button with the clock next to the lyrics button. **Earlier** and **Later** move them by half a second at a time, and Lunar remembers it for that song.
- Some songs have lyrics without times. They do not move; scroll them yourself.
- Not every song has lyrics, and some contain mistakes: volunteers write them.

Lunar does not keep a list of what you play.

## 5. Pomodoro (focus timer)

The **Pomodoro** page is the third page.

- Choose a length (15, 25, 45 or 60 minutes, or **−** and **+** for 1 to 180 minutes), then **Start**. Lunar remembers the last length.
- While the time runs, Lunar turns on Windows **Do Not Disturb** (alarms only). A line on the page says whether Windows really turned it on.
- **Pause** stops the time and turns Do Not Disturb off until you **Resume**. **Stop** ends the session.
- At the end, or when you stop, Do Not Disturb goes back to exactly how it was. If you already had it on, it stays on. If you change it yourself during a session, Lunar leaves your choice alone.
- If Lunar is closed unexpectedly during a session, it puts Do Not Disturb back the next time it starts.

What Do Not Disturb does is Windows' choice, not Lunar's:
- Windows holds back notification banners and keeps them in the notification centre.
- Alarms, and apps on your Windows priority list, can still come through.
- Apps that draw their own pop-up windows are not affected.
- If Windows does not let Lunar turn it on, the timer still runs, the page says so, and **Open focus settings** takes you to Windows' own setting.

The way Lunar turns on Do Not Disturb is not officially documented by Microsoft, so a Windows update may stop it working; the page then says so.

## 6. File converter

Your original files are **never changed**. Results are new files.

### What can be converted

| From \ To | PNG | JPG / JPEG | Word (DOCX) | PDF |
|---|---|---|---|---|
| PNG | — | ✓ (transparent areas get the background colour you choose) | ✓ picture placed in a document | ✓ one page per picture |
| JPG / JPEG | ✓ | — (same format) | ✓ picture placed in a document | ✓ one page per picture |
| PDF | ✓ one picture per page | ✓ one picture per page | ✗ not in this version | — |
| Word (DOCX) | ✗ not in this version | ✗ not in this version | — | ✗ not in this version |

Before you convert, Lunar tells you what each route does. For example:
- JPG loses some detail and fills transparency.
- A picture placed in Word or PDF is a picture, not editable text: there is no text recognition (OCR).

### How

1. **Add files:** press **Add files**, drop files onto the page, or drop them onto the **closed island**: it says "Drop to convert" and opens this page with your files. Up to 100 at a time. Nothing converts until you press Convert.
2. **Pick a format.** Formats that cannot be made from your files are shown but disabled.
3. **Choose options** (only the ones that apply):
   - JPEG quality (1–100);
   - background for transparent areas;
   - page size, margin and how the picture sits on the page, for PDF;
   - resolution (72, 150 or 300 pixels per inch) and which pages, from a PDF;
   - the password of a protected PDF, which is kept in memory only and never saved.
4. **Choose where to save.** By default results go next to your files; you can choose another folder.
5. **Choose what happens if a result's name is taken:** add a number (the default), replace (Lunar asks you to confirm), or skip.
6. **Convert.** Each file shows its progress. You can **Cancel** one or all of them, **Retry** a failed one, and **Show in folder** a finished one.

You can close the island while files convert; the work continues. When a conversion finishes, the eyes smile if they are shown.

### Limits

These limits protect your PC from damaged or hostile files:
- up to 100 files per batch;
- up to 200 MB per file;
- up to 200 pages per PDF;
- up to 50 megapixels per picture.

A file outside the limits, of the wrong type, or damaged is refused with a reason. A cancelled or failed conversion leaves no partial file behind.

## 7. Notes and recordings

The **Notes** page keeps short plain-text notes on this PC.

- **New note** opens an empty note: just type. Lunar saves it on its own about a second after you stop typing, and again when you close it.
- **Done** or **Esc** closes the note (Esc closes only the note, not the island). A note left empty is removed when you close it.
- The list shows every note, newest first, with its first line and when it changed. It scrolls; there is no limit on pages.
- **Delete** (in an open note, the bin next to a note, or the **Delete** key) removes it at once; **Undo** brings it back for a few seconds.
- To type, click in the note: the island takes the keyboard while you type and gives it back when you click elsewhere. The arrow keys move the cursor in the note; they never change the page.

Limits: up to 100,000 characters per note and 10,000 notes. Lunar tells you when one is reached.

Notes are stored only on this PC in `%LocalAppData%\Lunar\notes.json`, with the previous version kept as `notes.json.bak`. They are not encrypted: anyone who can open your Windows account's files can read them. If the file is damaged, Lunar keeps it aside as `notes.corrupt.json`, opens the last good copy and tells you. You can back up your notes by copying `notes.json`.

### Records (voice recorder)

The **Notes | Records** switch at the top of the page opens the recorder.

- **Microphone:** **Automatic** uses the Windows default microphone and follows it. You can pick another one; Lunar remembers it. The microphone cannot be changed during a recording.
- **Record** starts. **Pause**/**Resume** and **Stop** are on the page and in the closed island. Stop saves at once.
- **Where:** recordings are saved as MP3 files named by date and time, for example `Recording 2026-11-09 14-30-05.mp3`, in `Music\Lunar Recordings` unless you choose another folder. A name already taken gets ` (2)`. **Show in folder** opens it.
- **Nothing is lost silently:** if the microphone disappears, the PC sleeps or something fails, what was recorded so far is saved and Lunar tells you. Exiting Lunar during a recording saves it first. A recording stops on its own after 12 hours, or when the folder's drive has less than 100 MB free.
- **Microphone permission:** if Windows privacy settings block microphones for desktop apps, the page says so and **Open microphone settings** takes you there. Lunar opens no microphone until you press **Record**, and Windows shows its own microphone sign while it is recording.
- **Ask first.** Tell people before you record them. In many places recording a conversation without everyone's consent is against the law.

## 8. Usage page (optional, off by default)

This page shows your **Claude** 5-hour and weekly limits: the percentage used and when each resets. It needs **Claude Code** signed in on this PC.

- It is **off** until you turn on **Show Claude usage**. Before that, Lunar makes no network request.
- When it is on, Lunar reads Claude Code's sign-in on this PC, read-only, and asks Anthropic for your limits over HTTPS. It does this about every 5 minutes while the island is open and about every 15 minutes while it is closed. **Refresh** reads the limits again.
- When a limit that was in use resets, a small notice appears at the bottom right of the screen for 10 seconds.
- If Claude Code is not signed in, or the sign-in has expired, the page says so and makes no request.
- This uses an Anthropic address that is not officially documented, so it may stop working at any time. See the privacy notice for details.

Lunar is not made by, or affiliated with, Anthropic.

## 8a. Screen translation

Lunar can read the text on the screen you are working on and show it translated into **English**, **Indonesian** or **Japanese**, drawn over the original text.

**Before the first use** (one time, free):
1. Sign in to the Azure portal (https://portal.azure.com) and create a **Translator** resource with the **Free (F0)** tier. Microsoft lists about 2 million characters a month for free; a full screen is usually 1,000 to 5,000 characters. Creating the account and the resource is your step; Lunar never does it for you.
2. Copy one of its **keys** and, unless the resource is "global", its **region** (for example `southeastasia`).
3. In Lunar: **Settings → Screen translation**, paste the key, press **Save key**, fill in the region and press **Apply**, then press **Test**.

**To translate:** press **Ctrl+Alt+T**, or the Translate button at the top of the System page, or **Translate screen** in the tray menu. The first time, Lunar asks whether it may send the screen's text to Microsoft; press **Allow**. While it works, the closed island says "Translating…" with Cancel.

**In the translation view:**
- Each translated passage covers its original text, in a matching colour.
- Choose **English**, **Indonesian** or **Japanese** at the top to translate the same picture into another language.
- Hold **Show original** to see the screen as it was.
- **Copy text** copies the whole translation.
- **Close**, **Esc** or the shortcut again closes the view.

Good to know:
- It is a picture of the moment. It does not follow scrolling or changes underneath; close it and translate again.
- Text already in the chosen language is left as it is.
- Japanese text needs Windows' Japanese language (OCR) to be installed. Indonesian is read with the English reader.
- Protected video and some apps show black to Lunar and cannot be read.
- It is machine translation and can be wrong.
- If another app already uses Ctrl+Alt+T, Settings says so; click the shortcut field and press other keys, such as `Ctrl+Alt+Y`.

## 8b. The dock

**Settings → Dock → Show the dock** puts a floating glass dock at the lower edge of the screen in place of the Windows taskbar. It is off by default.

- It shows Start, the apps you keep in it and the apps that are open. A dot below the icon marks an open app, a longer line the one in front. The first time, it keeps the apps that are on the Windows taskbar at that moment; take out what you do not want.
- A click opens an app or brings it forward. The right mouse button offers a new window, keeping or removing the app, moving it and closing its windows.
- Drag an icon to change the order. **Icons grow under the pointer** can be turned off.
- **Ctrl + Alt + D** moves the keyboard to the dock. Choose with the arrow keys and leave with **Esc**.
- **Transparency of the dock** sets how clear the glass is.
- **A maximized window gets all of the lower edge.** The dock slides away while a window is maximized, or reaches the lower edge in a split screen. Rest the pointer at the very bottom of the screen and the dock comes back; it goes again when the pointer leaves. Tray panels in the lower corner go and come with it. **Ctrl + Alt + D** brings it too.
- **In a game or another full-screen app** the dock and the tray stay away completely, also when the pointer touches the edge.

**The Windows taskbar** comes back when you turn the dock off or close Lunar, also after Lunar was ended by force. If you had set it to hide automatically, it stays that way.

**With several displays** the dock stands on the display that Lunar is shown on (**Settings → Island**). On the others the Windows taskbar hides itself and comes when the pointer touches its edge.

## 8c. The tray

**Settings → Tray → Show the tray** puts two small glass panels in the corners of the screen, with or without the dock. The tray is off by default and has its own transparency. Each panel has its own corner, lower right or upper right:

- **Status:** the icons of other apps, downloads, Bluetooth, Wi-Fi, volume, battery and the clock.
- **RAM, CPU and GPU:** three rings with the percentage in use, read every two seconds.

In the upper corner Windows keeps a strip free for the panels, so the buttons of maximized windows stay below them. In the lower corner they hide behind a maximized window together with the dock.

**A click on an icon opens its own small panel.** A second click on the icon, or a click anywhere else, closes it.

- **Arrow:** the icons of other apps, in Windows' own list.
- **Downloads:** a bar for the browser and one for Steam, with how much is done, the total size and the speed in megabytes per second (MB/s). Each has its own switch in Settings and is off by default; the button is there while one of them is on. While something downloads, the button shows a ring with the progress.
  - The browser bar works with Chrome, Edge and other Chromium browsers, not with Firefox. Several downloads are added up.
  - Steam's speed is what the Steam program receives, so it can include other things that Steam loads at the same time.
- **Bluetooth:** a switch and the connected devices. While a device is connected, the icon becomes that device, with its battery when Windows knows it. Many devices tell Windows no battery level.
- **Wi-Fi:** a switch and up to six networks in reach. A click joins one that Windows already knows. For a new one, **Other networks** opens Windows' own list, where you type the password. If Windows does not let Lunar see networks, the panel says so and opens the location settings of Windows.
- **Volume:** a slider and mute.
- **Battery:** the charge, and whether the charger is connected.
- **Clock:** a calendar.

## 9. Settings

Open it from the tray icon → **Settings**. Choose a category at the left, with the mouse or the arrow keys. Changes apply at once, except where noted. At the top of **Appearance** a small picture shows the island, closed and open, as you change it; what it plays is made up.

| Category | Choices |
|---|---|
| General | **Start with Windows** (the same switch as in the tray menu). **Show the introduction** (see 2). **Language**: Match Windows, English or Bahasa Indonesia (applies the next time Lunar starts). **Reset all settings**: everything goes back to its default, which also turns the Usage page off |
| Island | Whether the island is shown at all. Which display shows Lunar, and the distance from the top of the screen. **Close the island when I click somewhere else**, **Show a small card when I click a running activity** and **Hide the island in full-screen apps** (all on by default). The shortcut that opens the island, and the order of the pages (see 2) |
| Appearance | Theme: Match Windows, Dark or Light. **Island style**: Pill or Notch. **Island material**: black or glass, with its transparency. **When to show the eyes**: while closed, always or never. **Reduce motion**: no slides, fades or confetti; Windows' own animation setting is always respected. **Animated eyes**. **Show music in the collapsed island** and **Colour the open island like the music** |
| Dock | **Show the dock**, its transparency and **Icons grow under the pointer** (see 8b) |
| Tray | **Show the tray**, the corner of each panel and the transparency, **RAM, CPU and GPU**, **Downloads in the browser** and **Download in Steam** (see 8c) |
| Notices | **Show Windows notifications in the island**, **Only in Lunar, not in the corner too** and **Show what a notification says** (all on by default, see 2). **Short notices in the island** (on by default) and **Also for volume and brightness** (off by default, see 2) |
| File converter | The default folder for converted files |
| Screen translation | On or off; translate into the other language (English ↔ Indonesian), English, Indonesian or Japanese; your Azure Translator key (Save, Test, Remove) and region; the shortcut (see 8a) |
| Privacy | **Look up lyrics online** (off until you allow it) and **Remove saved lyrics**, which also removes the times you moved (see 4). **Detailed diagnostics**: more detail in the local log files (applies the next time Lunar starts). **Hide the island in screenshots and recordings** (on by default; the dock and the tray are always visible there, see 2). **Hide Lunar while the screen is duplicated** (on by default, see 2) |
| Updates | **Check for updates** (on by default): once a day Lunar asks GitHub for the newest release. The line below says which version you have, or offers **Install now** when a newer one is out |

Settings are saved only on this PC, in `%LocalAppData%\Lunar\settings.json`. If that file is damaged, Lunar uses the last good copy or the defaults and tells you so.

## 10. Privacy in short

- No telemetry, and none of your files are uploaded. Conversions run on your PC.
- Notes and recordings stay on this PC and are never logged or sent anywhere. The island is kept out of screen sharing and screenshots unless you turn that off; the dock and the tray are not.
- Network use: the daily update check (GitHub sees your IP address and that Lunar asked; you can turn it off), the update download when you choose **Install now**, the Usage page only after you turn it on, and screen translation only when you ask, with your own key, after you allowed it (only the text is sent to Microsoft, never a picture), and lyrics only after you allowed it (only the title and the artist are sent to LRCLIB).
- Notifications are shown from memory and never saved, logged or sent.
- For its glass Lunar reads what the windows behind the island, dock or tray show in that strip. The strip stays in memory for a moment and is never saved, logged or sent. Names and addresses of downloads are never shown or kept.
- The music bars read only the level of what is playing, never the microphone, and keep nothing.
- Local logs (`%LocalAppData%\Lunar\Logs`, at most about 7 MB) record what happened, never what you were doing. They never contain file names, file contents, note text, passwords, Wi-Fi names or what you play.
- The full notice is `PRIVACY.md` in the program folder (`%LocalAppData%\Programs\Lunar`), next to this guide.

## 11. Known limitations of this version

- **Windows 11 x64 only.** Windows 10 is not supported.
- **Word (DOCX) files cannot be converted to PDF or pictures, and PDF cannot be converted to editable Word.** Word files can only be made from pictures.
- **The installer is not signed.** Expect a SmartScreen warning. An update is checked against the file GitHub lists for the release, which proves it arrived intact, not who published it.
- **Do Not Disturb** is turned on in a way Microsoft does not document, so a Windows update may stop it. The timer and the notifications in the island then still work, but Windows shows its own banners too.
- **Wi-Fi and Bluetooth switches** depend on Windows and your device's driver. Where they are not allowed, Lunar sends you to Windows Settings.
- **Seeking** depends on the media app.
- **External monitor brightness** depends on the monitor (DDC/CI) and was not tested on a real external monitor.
- **Screenshots of the island are not possible** while **Hide the island in screenshots and recordings** is on (see 2). Whether Windows Magnifier shows Lunar was not checked.
- **Not yet checked on real hardware:**
  - a second monitor, also with a different scaling, for the island, the dock and the tray;
  - the dock after Windows Explorer restarts;
  - Narrator (the screen reader) reading every control;
  - hiding over full-screen games, videos and slide shows on a real screen;
  - Remote Desktop;
  - hiding in Duplicate mode with a real projector, a docking station or a DisplayLink adapter.
- **Screen translation** needs your own free Azure Translator key and an internet connection, and depends on Microsoft's free allowance. It was not yet checked with a real key.
- **Dock:** it does not show the number of unread messages, and files cannot be dropped on its icons. An app that runs as administrator may not come forward; use Alt + Tab. Microsoft offers no official way to replace the taskbar, so a Windows update may change how well it steps aside.
- **Downloads:** Firefox is not supported, and the Steam bar was not checked with a live download.
- **Music bars** follow everything Windows plays on the default speakers, including notification sounds.
- **Languages:** English and Bahasa Indonesia.

## 12. If something goes wrong

| Problem | Try |
|---|---|
| The island is not visible | An app may be full screen, or the screen duplicated: point at the tray icon, it says so. Use the tray icon → **Open**. Check **Settings → Island**. Exit and start Lunar again |
| The Windows taskbar is missing | Turn off **Settings → Dock → Show the dock**, or exit Lunar. If Lunar stopped unexpectedly, start it once: it puts the taskbar back |
| The tray icon is hidden | Click the **^** arrow in the notification area. You can drag Lunar's icon out of it |
| A switch says Windows refused the change | Use the **Open Settings** button it offers, or change it in Windows Settings |
| A conversion was refused | Read the reason shown next to the file: limits, file type, damaged file or a password needed |
| Typing in a note goes to another app | Click inside the note first; the island takes the keyboard only after that click |
| The brightness row says it can't be changed | Your display does not allow it from Lunar. Use **Settings** in that row (Windows display settings) or the monitor's own buttons |
| Lunar does not start with Windows | Turn it on in Settings, and check **Task Manager → Startup apps** |
| Record is greyed out or says the microphone is blocked | Connect a microphone, or use **Open microphone settings** and allow desktop apps to use it |
| Record says Windows couldn't open the microphone | Close other apps that may be using it, pick another microphone in the list, or use **Open microphone settings** and allow desktop apps to use it |
| Do Not Disturb did not turn on | The Pomodoro page says why. Use **Open focus settings**, or turn it on yourself; the timer works either way |
| An update says the file did not match | Nothing was installed. Try again later, or download `Lunar.msi` from the releases page and run it |
| Something else | Turn on **Detailed diagnostics**, restart Lunar, reproduce the problem, and look in `%LocalAppData%\Lunar\Logs` |

Lunar is licensed under the Apache License, Version 2.0. The program folder (`%LocalAppData%\Programs\Lunar`) holds:
- this guide (`USER_GUIDE.md`);
- the privacy notice (`PRIVACY.md`);
- Lunar's licence and notice (`LICENSE.txt`, `NOTICE.txt`);
- the licences of the third-party components Lunar includes (`THIRD_PARTY_NOTICES.txt`).
