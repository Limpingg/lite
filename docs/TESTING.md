# Testing LiteSynapse

## 1.3.1: the page is there at the click

Milliseconds in Wine on the build machine (`uibench 6`, the builds taking turns, twice each); Windows itself is not
measured. "Page drawn" is the time from the click until all of the page is drawn, 1.2.33 / 1.3.0 / 1.3.1. "Picture" is
the time until the finished picture of the page is on the window in 1.3.1, on later visits.

| Page | Page drawn, first visit | Page drawn, later visits | Picture | 1.2.33 / picture |
|---|---|---|---|---|
| Home | 51 / 28 / 11 | 62 / 32 / 21 | 2.4 | 26x |
| Macro | 222 / 93 / 34 | 85 / 30 / 30 | 2.4 | 36x |
| Linked Games | 744 / 167 / 42 | 233 / 40 / 35 | 2.3 | 99x |
| Naga, Customize | 210 / 70 / 25 | 113 / 38 / 30 | 2.6 | 43x |
| Naga, Performance | 153 / 43 / 38 | 61 / 15 / 10 | 2.8 | 22x |
| Naga, Lighting | 125 / 52 / 49 | 62 / 22 / 19 | 2.2 | 28x |
| Naga, Calibration | 134 / 53 / 41 | 113 / 43 / 36 | 2.4 | 46x |
| Settings | 249 / 87 / 44 | 226 / 51 / 40 | 2.3 | 96x |
| Performance, first tab | 216 / 73 / 62 | 88 / 43 / 32 | 2.1 | 41x |
| Performance, second tab | 165 / 55 / 48 | 53 / 15 / 12 | 2.7 | 20x |

100 times 1.2.33 is reached or nearly reached by Linked Games and Settings only. The other pages never took 200 ms, and
the picture takes about 2 ms whatever the page. On the first visit Macro, Linked Games, Calibration, Settings and the
Performance tabs have no picture yet (20 to 66 ms); the others do.

- The finished picture first (`RetainedWindow.cs`). The window is kept as one picture per page. At a click on a tab or a
  pill it goes on the window in one copy; the real change is made right behind it and held against it. A page gets its
  picture first only when everything on it is known to be what the change will show, otherwise it opens as in 1.3.0.
- How often that is, in a walk that clicks like a person and changes settings, macros and profiles in between: 80 % of
  the clicks in the first run (537 clicks), 70 % in the second (356). Settings gets it for about half of the clicks and
  Calibration for a third: Wine prints their lists and scroll bars differently from what it shows.
- 691 pictures shown first in those two walks were held against the window after the change: none was wrong. In the
  speed runs one of 138 was: the "Razer Synapse" line on Home changed between the picture and the page, and was right
  about 10 ms later.
- A second click 5 to 30 ms after the click on a tab reached the control on the new page 120 times of 120, at 100, 125
  and 150 %.
- Random stress, 12 rounds of 40 actions at 100, 125 and 150 %, with "Fast pages" on, off and changed in between: no
  wrong pixel. Photos of every page at 100 and 150 % are the same as in 1.3.0, pixel for pixel, but for the version and
  the log on the Settings page.
- Found in review and fixed: getting the pages ready while the window rests put the DPI slider back under an arrow key
  that was still held.
- The note under the macro steps no longer sits a line too high after the window was maximised.
- Nothing of it runs while the window is left alone (0 wake-ups in 40 s, window open) or while a game is in front (no
  pictures kept; the same wake-ups as 1.3.0).
- Memory in Wine, private: 42 MB in the tray, 83 MB with the window open and every page ready, 61 MB after it closed
  (1.3.0: 42, 70 and 62). At 150 % or with a very large window the pictures may take up to 96 MB while it is open.
- One Windows drawing object (a font) stays for every time the window is opened, as in 1.3.0. In Wine it is made by
  Wine's own text box code; not checked on Windows.
- When the window closes, one log line tells how the page changes went: `window: 60 page changes, 45 with the picture
  first: to the picture median 2.2 ms ...`.

Check on the real PC: pages look right when changing them quickly, also right after changing something on a page; if one
does not, turn "Fast pages" off in Settings and say which page it was. The `window: ... page changes` line in the log
has the real times.

## 1.3.0: mouse only, smooth drawing, pages from kept pictures

Milliseconds in Wine on the build machine, from the click until the page is fully drawn, 1.2.33 / 1.2.34 / 1.3.0
(`uibench 6`, the three builds taking turns, twice each); Windows itself is not measured.

| Page | First visit | Later visits |
|---|---|---|
| Home | 36 / 33 / 17 | 40 / 39 / 20 |
| Macro | 153 / 107 / 55 | 54 / 53 / 20 |
| Linked Games | 428 / 99 / 115 | 156 / 83 / 27 |
| Naga, Customize | 170 / 78 / 61 | 84 / 34 / 27 |
| Naga, Performance | 111 / 48 / 25 | 43 / 43 / 10 |
| Naga, Lighting | 88 / 38 / 32 | 38 / 38 / 14 |
| Naga, Calibration | 106 / 34 / 36 | 80 / 29 / 28 |
| Settings | 204 / 81 / 61 | 155 / 82 / 32 |
| Performance, first tab | 103 / 39 / 43 | 62 / 37 / 26 |
| Performance, second tab | 47 / 25 / 32 | 35 / 23 / 11 |

Later visits are 2 to 6 times as fast as in 1.2.33. That is not the 100 times asked for: for that the page's picture has
to be on the screen at the click, with the real change of page behind it, which is the next piece of work. The first
visit of Linked Games and of the Performance tabs is a little slower than in 1.2.34; with "Fast pages" off it is 76 ms
for Linked Games, and later visits 64.

- Mouse only. The BLACKWIDOW tab, keyboard profiles, keyboard lighting and the keyboard's device code are gone; the app
  talks to the Naga alone. Tabs: Home, Naga, Macro, Linked Games, Settings, Performance. A saved tab order keeps working.
- Old data is brought over once, at the first start, with a backup (`data migration 3` in the log). A side button that
  sent an arrow key on which a keyboard profile ran a macro now runs that macro itself. Not in profiles of anti-cheat
  games, where macros never ran. Then the keyboard profiles are removed. On the owner's data: `"dealer" side button 4
  (Up Arrow) now runs the macro "W Jumpthrow"` and `"gta" side button 4 (Up Arrow) stays as it is`. "Jumpthrow" was only
  on the keyboard's Right Arrow and is on no button now: the Macro page says so, and how to put it on one.
- Kept on purpose: FIX DEAD RAZER DEVICES (it also repairs a BlackWidow that Windows no longer starts), the two Windows
  key-input settings on the Performance page, and working the window with Tab, the arrow keys and Enter.
- Smooth drawing. The window, taskbar and tray icons are exact pictures for 16 to 256 pixels instead of one picture
  scaled by Windows; the logo is copied pixel for pixel; outlines and thin lines sit on whole pixels (`Pixels.cs`); text
  asks for ClearType when Windows has text smoothing turned off (`Smooth.cs`).
- Less work. The data files are read and written with generated code instead of reflection (`AppJson.cs`), about 40 to
  50 ms sooner at start in Wine. In the tray, and with the window open and left alone, the app does not wake up at all:
  0 wake-ups and 0 ms of processor time in 40 s.
- Pages from kept pictures (`Retained.cs`). Every control that draws itself keeps its finished picture, and a page is
  put on the screen as one picture. A picture is used again only while everything it was made from is the same.
  Settings has a switch for it, "Fast pages": off means every control draws itself each time, as before.
- The stress test compares, after every action and on a walk through all pages each round, every kept picture with a
  fresh drawing and the whole window with a plain drawing that uses no kept picture. 30 rounds of 40 actions at 100, 125
  and 150 % found no wrong pixel, with the switch on, off and changed in between.
- Memory in Wine, private: 42 MB in the tray, 70 MB with the window open and every page ready, 62 MB after it closed
  (1.2.34: 43, 54 and 51). The pictures are deleted when the window closes or the switch is turned off; Wine keeps
  such memory inside the app's own and does not hand all of it back, so Windows will show other numbers.

Not checkable in Wine, which smooths neither text nor shapes: how the icons, outlines and text really look on Windows 11,
which icon size the taskbar and Alt-Tab pick, and how fast the pages are there.

Check on the real PC: the `data migration 3` lines in the log after the first start; side button 4 in "dealer" throws
the W jumpthrow outside anti-cheat games; the taskbar, Alt-Tab and tray icons are sharp; every page looks right when
changing pages quickly, and if one does not, turn "Fast pages" off in Settings and say which page it was. In Wine the
window ends at the next click after the profile menu ("...") on the Naga page was open, inside WinForms' own menu code,
in 1.2.34 too: check that the menu works on Windows.

## 1.2.34: faster pages, versions only

Milliseconds in Wine on the build machine, 1.2.33 -> 1.2.34 (`uibench 6`); Windows itself is not measured yet.

| Page | First opening, switch | First opening with drawing | Later, switch | Later with drawing |
|---|---|---|---|---|
| Linked Games | 291 -> 27 | 359 -> 92 | 86 -> 14 | 163 -> 77 |
| Settings | 309 -> 75 | 351 -> 122 | 272 -> 74 | 312 -> 126 |
| Macro | 106 -> 44 | 143 -> 98 | 20 -> 10 | 56 -> 51 |
| Naga, Performance | 61 -> 5 | 102 -> 50 | 12 -> 4 | 48 -> 45 |
| Naga, Calibration | 64 -> 11 | 94 -> 39 | 57 -> 8 | 83 -> 33 |
| Naga, Customize | 100 -> 31 | 144 -> 77 | 42 -> 15 | 83 -> 34 |

- Pages stay in the window and are hidden; the page area is not drawn or laid out while they change places.
- While nobody touches the mouse or keyboard, and no game runs, the pages not opened yet are made ready behind the one shown.
- The drawing of the mouse and the rounded cards are drawn once and copied (`Picture.cs`); the log box only gets new lines (`LogTail.cs`).
- Opening the window (about 0.11 s) did not change, and neither did what runs during a game.
- Build numbers are gone from the window, the log, these notes and the installer's name: only the version is left.

## 1.2.33: 30 review rounds

- Macros: clicking the selected macro again keeps unsaved steps; editing a step does not move the list; waits can be set with
  the mouse alone; volume and media keys play back as themselves; the page says where macros really run.
- Sliders react to the left button only. A DPI or colour click no longer waits behind a paused profile write.
- A colour change just before going back to a game is written into the mouse's memory after the game, not during it.
- Profile Export files (.json) can be imported again. Importing over a profile makes a backup and names what it replaced.
  A macro (.xml) with a name that is taken gets a number and replaces nothing.
- A new profile gets its own lighting. RESYNC MOUSE closes the devices before Windows restarts them.
- Turning the media-key or Bluetooth service back on starts it.
- After a cancelled Windows shutdown the open window still closes when a game starts.

Check on the real PC: record Volume Down into a macro and run it in Notepad; RESYNC MOUSE; wheel-click on the DPI slider.

## 1.2.32: 800 DPI everywhere

- The 14 game profiles that were still at 400 DPI are set to 800 once, at the first start. A DPI changed by hand stays.
  The log says `data migration 2: ... 800 DPI on 14 profiles`.

## 1.2.31: the mouse is left alone while it is in use

- A slot switch waits until no button or key is held (at most 1 s). Clicking a game's window used to switch the slot while
  the click was still down, which could lose the click or leave a key stuck.
- Writing a profile into the mouse pauses while the mouse is moving (at most 2 s together), except when a game waits for it.
- FIX ALL no longer changes pointer acceleration; its own switch still does.

Check on the real PC: alt-tab in and out of a game by clicking, with a side button held; nothing sticks. The log says
`slot switch waited ... ms for a held button`.

## 1.2.30: 100 random sessions, faster pages

- `tests/UiStress` drives the real window through random sessions under Wine; `RandomizedTests` does the same for the
  onboard slots, the anti-cheat block and the profile lists (100 seeds each).
- Linked games: a row gets its buttons when it comes near the screen, not all of them when the page opens.
- The calibration table is only filled when it is shown; it used to be on every page change and game switch.
- Opening a page from the tray while a question is open ("Delete this profile?") no longer changes the page behind it: the
  answer could be used on the other device's profile.

Check on the real PC: LINKED GAMES scrolls smoothly, and every row has its buttons.

## 1.2.29: the interface follows Windows display scaling

- At 125 % and 150 % the text grew but the spacing, buttons and pictures did not, so pages looked cramped. Everything goes
  through one factor now (`Theme.Px`), read once at start. At 100 % every page is pixel for pixel what version 1.2.28 showed.
- The app uses the main monitor's scaling. On a monitor with another scaling Windows stretches it, so it can look soft there.
- Performance: a row's text no longer runs under its switch.
- After changing the scaling in Windows, exit LiteSynapse from the tray and start it again (or sign out and in).

Check on the real PC: the window, the tray panel, the profile menu and + ADD GAME menu at the scaling in use.

## 1.2.28: five review rounds - interface, Performance pages, background service

**Try these on the real PC first** (they could not be tried in the build container):
1. Naga > FIND A BUTTON: press each kind of button; the drawing shows it.
2. Naga > a button > READY-MADE > Copy, and one with the Windows key; press it in Notepad.
3. LINKED GAMES > + ADD GAME > New profile for a running game.
4. Start CS2 and leave it: the buttons and the lighting are right both times.
5. PERFORMANCE > WINDOWS: switch one row, APPLY, then UNDO MY CHANGES and APPLY; the row reads as before.

### Interface

- Home shows whether the mouse, keyboard, automatic switching and Synapse are as they should be.
- The button editor has named choices, a list of every key, ready-made actions, and says when a macro will not run.
- DPI buttons; lighting OFF and ON keeps the brightness; "Automatic game switching is off" with TURN ON.
- Macro waits are steps of their own that EDIT changes; a recording is added to, replaces, or is discarded.
- Linked games: PICK GAME, EDIT, REMOVE, and a switch for games with anti-cheat (macros are then off there).
- Switching the Windows keyboard language works while the window has the focus.

### Background service

- Anti-cheat protection now also covers Overwatch, Arc Raiders, Roblox, Sea of Thieves, World of Warcraft, Deceit and
  Marathon. A linked game can be marked as having anti-cheat (`HasAntiCheat` in games.json).
- After a sign-in the last game's profile is put back into the spare slot on the desktop, so the first game start is a
  slot switch. Check: sign in, wait 10 s, start CS2: the log says `switched, no write` and has no `mouse lighting` line.
- A write to the mouse stops when the game comes back during it. Check: alt-tab out of CS2, wait 3 s, alt-tab back at once.
- Replugging the keyboard no longer resets the mouse. Check: replug it; the log has no new `live slot` line.
- If the mouse refuses a game's profile, a tray message says so after the game has left the front.
- Renaming a profile writes it to the mouse on the desktop, not at the next game start.
- The low-latency GC mode is really on in linked games now (it needed `ConcurrentGarbageCollection`). Not measured on
  Windows yet: compare the idle private bytes with version 1.2.27, and look for `low-latency garbage collection was not accepted`.
- Closing the window gives its memory back to Windows. Not measured on Windows yet: compare private bytes 5 s after closing.

### Performance pages

- FIX ALL in builds up to 38 also turned off printing, notifications, search and a few more services, and kept no record of
  it. Those rows now say so when they are OFF; switch on what is missed. FIX ALL leaves them, the pointer speed and file
  sync (OneDrive and the like) alone now.
- Turning off Task Scheduler, Event Log, COM+ Event System or Font Cache says "Windows needs this on" and asks first.
  Off reads HURTING. Turning one back on does not ask.
- Hardware-accelerated GPU scheduling OFF always writes a value now, even when the PC had none before.
- "Store apps running in the background" is YOUR CHOICE on a dual-chiplet X3D without Process Lasso, because it may stop
  Xbox Game Bar. Check: switch it OFF, restart, and see whether the second chiplet still parks in CS2.
- "Suggested apps and auto-installs" is YOUR CHOICE: Microsoft supports it only on Enterprise and Education.
- **DEVICE no longer stops the mouse and keyboard from waking the PC.** Turning power saving OFF writes only that setting.
  Builds up to 38 also turned waking off: "Wake the PC from sleep" has a switch per device now, and FIX ALL leaves it alone.
  Check: turn power saving OFF and wake ON for the keyboard, put the PC to sleep, press a key. If it does not wake, turn
  power saving ON for it too and try again (not known yet whether OFF alone blocks waking).
- DEVICE lists each monitor's refresh rate, the highest it offers at that resolution, and the graphics chip it is plugged
  into. DISPLAY SETTINGS opens the Windows page. Check: the rates match Windows; set 60 Hz once and press CHECK AGAIN.
- START-UP switches machine-wide and Startup-folder programs too, with Task Manager's own switch. Programs that start for
  every account read YOUR CHOICE. Check: turn one off, look at Task Manager's Startup apps, turn it back on.
- WINDOWS and SERVICES say which rows LiteSynapse changed and when; UNDO MY CHANGES flips those back, then press APPLY.
- CHECK AS ADMIN is gone: LiteSynapse always runs as administrator, so CHECK AGAIN and the first opening of WINDOWS read
  everything. Check: right after a start, dynamic tick and TCP auto-tuning do not read CAN'T TELL.
- What was refused, cancelled or not finished is red instead of green.
- The restart notice appears only when a setting that needs it was really changed, and says to use Restart, not Shut down.
- The USB power plan row reads EITHER IS FINE once the mouse and keyboard are kept awake. On RAZER, an installed Synapse,
  the RzCommon driver and firewall rules read EITHER IS FINE; what runs or starts by itself still reads HURTING.
- The lists show the row picked with the keyboard, and Tab into a list picks its first row.
- The record of what the PC had before (`perf-applied.json`) is saved with a `.bak`, which is used when the file is broken.
- Contact Data and Windows Image Acquisition go back to Manual, unless this PC had them on Automatic.

## 1.2.27: Snap Tap removed, nothing in software in anti-cheat games, review fixes

**Removed.** Snap Tap, its settings, and the Competitive safe switch. While CS2 or another anti-cheat game is in front the
keyboard hook is removed and no key is sent; the buttons come from the mouse's own memory. There is no override.

**Refresh rate.** Nothing in LiteSynapse runs per frame; timing is in milliseconds. ADD KEY and ADD MOUSE now hold for
20 ms, longer than one frame at 60 Hz (16.7 ms), so a game that samples once per frame sees them at 60, 240 and 540 Hz.

**New.** Naga lighting page (effect, colour, brightness). The button editor shows and sets Ctrl, Shift and Alt, and can bind
Tab and Esc. Button drawings, the button editor, the profile menu and the Performance lists work from the keyboard.

**Fixed.** Highlights of a four-area review in which every finding was checked by a second reviewer:
- a failed or partial profile write to the mouse is retried; the user's own slot is no longer forgotten after one missed answer;
- import and RELOAD CONFIG update the mouse; macros on side buttons are imported; steps left out of an import are reported;
- an interrupted save is finished at the next start; a failed save says so;
- the macro recorder records mouse buttons, Tab and arrows, and a held key once;
- unsaved macro edits are not lost when the window closes; saving a button keeps its modifiers and its profile;
- Enter in a dialog no longer presses the button behind it; two quick clicks count as two;
- the Defender scan no longer reports "found nothing" when it never ran;
- TURN ON RAZER SERVICES also restores Razer's sign-in autostart and tasks.

**To check on the real mouse (not possible in the build container):** all of the lighting page; a side button running a macro
(F13-F24); Ctrl/Shift/Alt with a key on a button; the profile switch when CS2 starts and ends.

## 1.2.26: macros on the Naga's side buttons

Macros could only be started with the arrow keys, which a one-handed player with the hand on the mouse cannot reach.
A side button can now run one: Naga page > click a side button > M (macro) > pick it > SAVE. Stored as
`MACRO:<name>`. The mouse is written with F13 (side 1) .. F24 (side 12) for such a button, and the keyboard hook runs
the macro when that key arrives. It works with the profile running from the mouse's memory, and with software remaps.

Not changed: games that ignore injected input (CS2, FACEIT) still ignore a macro, and Competitive safe still blocks it.
A side button bound by hand to the literal key F13-F24 shares that trigger with the matching side button.

NOT yet confirmed on the real mouse: that the Naga accepts F13-F24 as onboard keys. To test: bind a macro that types
"abc" to side button 1, turn on Run macros anywhere, press it in Notepad. The log says "macros side button 1 = ...".

## 1.2.25: 8-round bug hunt - 9 confirmed fixes

An 8-round adversarial bug hunt (each finding independently verified: 18 raw -> 9 confirmed, 9 refuted).

- **Keyboard controls re-fired on auto-repeat (regression from 1.2.23 and 1.2.24).** The new OnKeyDown handlers ran on
  every WM_KEYDOWN, so *holding* Space/Enter on a focused control re-fired it ~30x/s. On a Settings toggle that
  machine-gunned heavy work (onboard HID writes for "Run selected profiles on the mouse", Task Scheduler churn for
  "Start with Windows", engine reloads) and left the switch in a random state; on the delete-game button it would
  repeat. Fixed by acting on key-UP (one activation per physical press) across Toggle, PillButton, ChoiceButton,
  IconBtn, ThumbButton, Card - matching how WinForms' own buttons work.
- **Post-game memory reclaim could hitch desktop typing (version 1.2.22).** With "Run macros/Snap Tap anywhere" on, the
  keyboard hook stays armed on the desktop; the reclaim's blocking compacting GC would pause the armed hook thread.
  Added the `EngineBusy` guard (mirrors UiHost.ReleaseMemory) so it never runs while the hook is live. Also dropped
  the working-set trim (`SetProcessWorkingSetSize(-1,-1)`) - it paged out the warmed-up hook/output code, the exact
  fault the old TrimMemory was defanged to avoid. Reclaim is now GC-only and hook-safe.
- **Naga button mapped to middle-click rapid-fired while held.** The onboard key auto-repeats; a mouse button is
  edge-triggered, so MIDDLEDOWN was re-sent each repeat. Now deduped on state change (one down, one up).
- **Device-worker data race on the live profile.** Editing mouse buttons while a profile apply ran had the UI
  thread mutating the same Buttons dictionary the device worker was enumerating for an onboard write - a swallowed
  "collection modified" throw (slot left half-written) or, rarely, a corrupt/looping worker. Fixed by handing the
  worker a private `MouseProfile.Clone()` taken under the lock, and routing the UI's button edits through
  `app.Edit` (same lock) so the snapshot is consistent.
- **Three "keep it on" services were mislabelled.** Windows Event Log, Task Scheduler and COM+ Event System now
  carry KeepOn=true, so turning them off does not read "that helps performance". (It read "puts the safe default
  back" until the next build; see the top.)
- **CleanMacro dropped mouse-button steps** (turned them into empty waits) - now preserves `Mouse` and keys
  Ext/Down off any event, not just a key.
- **Tray flyout footer** showed a hardcoded "v1.0" - now the real version.

672 tests.

## 1.2.24: full keyboard operability (usable with no mouse)

From a multi-agent map + design of every clickable custom control. The window is now operable from the keyboard
alone (fallback if the mouse breaks). Shared `Theme.FocusRing` helper draws a green focus ring; each control mirrors
the version 1.2.23 Toggle pattern (TabStop + Selectable, IsInputKey, Space/Enter activation, OnGotFocus/LostFocus
Invalidate, Focus() on click).

- **Tab strips** (TopTabs, PillTabs): Tab reaches the strip; Left/Right (and Home/End) move the ring through the
  *visual* order; Enter/Space commits (fires the same Changed path as a click). Ring on the focused tab.
- **Buttons** (PillButton, ChoiceButton, IconBtn, ThumbButton): focusable, Enter/Space re-raises Click with
  sender=this (ChoiceButton's handler reads sender.Tag, so this is load-bearing). IconBtn/ThumbButton draw their
  ring before their early-return paint branches.
- **Sliders** (GreenSlider): Left/Right/Up/Down = +/-Step, PageUp/Down = ~10%, Home/End = Min/Max; Changing on
  key-down, Committed on key-up. Ring drawn first (before the !Bubble early return).
- **Dropdowns** (DarkCombo): Down/Up/Enter/Space opens; in-form combos now always use the inline list (a ListBox
  in a ToolStripDropDown won't take keyboard focus), which already handles arrows/Enter/Esc. Field rings when focused.
- **Home cards** (Card): only the clickable (Hand-cursor) tiles join the tab order; Enter opens the page.
- **KeyCapture bug fixed:** it returned true for every key while focused, trapping Tab/Shift-Tab/Esc so a keyboard
  user could never leave the bind field. Now Tab/Esc fall through to normal focus movement.
- **Tab order + initial focus** (MainForm): top tabs -> sub-tab bar (sub-tabs before the profile picker) -> page
  body; the window focuses the top tab strip on open so there's always a ring to Tab from. No AcceptButton (the
  borderless window's painted controls aren't IButtonControl; Enter reaches the focused control's OnKeyDown).

Deferred to the next build (riskiest / least needed with a dead mouse): per-row keyboard on the Performance tweak
list (its APPLY / FIX ALL / CHECK AGAIN buttons already work by keyboard) and the mouse-image button editor
(diagrams + assign popup).

To test with no mouse: open the app (ring on the top tabs), Tab/arrows to move, Enter to pick a tab, Tab into the
page, Space/Enter on buttons and toggles, arrows on the DPI slider, Enter on the profile dropdown then arrows+Enter.
670 tests.

## 1.2.23: UI fixes (toggle render bug + honesty/usability)

First batch from a multi-agent UI review. The headline is the user-reported Settings bug.

- **Settings toggle render bug (fixed).** "Run macros anywhere" and "Run Snap Tap everywhere too" rendered thin /
  jammed because those two labels were long enough to reach the toggle column (x=420), and a transparent WinForms
  label repaints its parent's background across its whole rect - painting card colour over the switch's left edge.
  Fix in `Row()` (MainForm.cs): cap the label width (`MaximumSize = 360`), keep the switch above the label in
  z-order (`BringToFront`), and drop the note below a wrapped label. Also trimmed the two labels (the detail is
  already in the note under each). The other five switches were never affected.
- **Macro IMPORT / EXPORT were unreachable.** The macro editor's button row was a fixed-80px docked-bottom
  FlowLayoutPanel, so when the six buttons wrapped to three rows the third (IMPORT/EXPORT) was clipped off, and the
  step-button row clipped SAVE/REVERT. Now `AutoSize + GrowAndShrink` so the row reports its true height.
- **Dead affordances made honest.** The grey "?" badge painted on every card did nothing (no handler anywhere) -
  removed. The "Standard | Hypershift" switch on the Naga Customize view looked interactive but had no handlers and
  Hypershift isn't supported - replaced with a plain "Standard layer · Hypershift not supported yet" note. The
  disabled "Sensitivity Stages" toggle now says "not supported yet - one DPI is used".
- **Keyboard-operable toggles.** Toggles are now TabStop + Space/Enter + a focus ring, so the window can be driven
  one-handed from the keyboard.
- **Linked Games empty state.** A fresh install / empty search showed blank space; now a "No games linked yet…"
  (or "No games match your search.") line.
- **Small wording:** home card says "buttons mapped" (calibration was removed long ago); the record dialog now
  spells out that Cancel discards the recording.

Deferred to the next build (bigger UI pieces / need care): the real Naga lighting editor + keyboard white-effect
picker (the lighting backend already exists, the page is just a stub), device-info readout (firmware/edition/mode),
page auto-scroll for small screens, the keyboard PERFORMANCE→SNAP TAP rename (shares a title path), and the
DPI-clutch button (touches the input hot path). 670 tests.

## 1.2.22: post-game memory reclaim + tiny leak audit

Done in response to "reset its memory after every Counter-Strike so it doesn't fill up / leak." A verified
multi-agent leak audit (4 finders by dimension, each finding adversarially re-checked) came back almost clean:
of six suspected leaks, five were refuted (the log queue is bounded by its writer, the hook-reinstall handle
never actually orphans, the macro wait-handles live once for the app's life, device handles are balanced across
reconnects, GDI fonts are bounded per window-session and GC-finalized). **One real but tiny item confirmed and
fixed:** `InputEngine.nagaCache` (a per-device "is this the Naga?" cache keyed by the raw-input device handle)
grew one small entry per keyboard replug and was never cleared - and only while software remaps were active. Now
cleared alongside `recentRaw` when the raw-input sink is torn down (InputEngine.UpdateRegistration).

**Post-game memory reclaim (new).** After a linked game leaves the foreground for good, LiteSynapse now forces a
full compacting garbage collection and hands the freed pages back to Windows (so the drop shows in Task Manager).
This is deliberately gated so a blocking GC can never hitch a match:

- Scheduled on the SAME debounce as the mouse restore (`ServicePlan.RestoreDelayMs`, 3s), via a `"reclaim"` job on
  the device-worker thread (`Native.ReclaimMemory`). A quick alt-tab out and back cancels it (`worker.Cancel`).
- At run time it re-checks `gameInFront`/`InGame` and the live foreground window, and bails if any linked game is
  up - the same guard `UiHost.ReleaseMemory` already uses on window close.
- Runs on the desktop only, at most once per real game-leave; never touches the device, so it can't collide with
  the mouse restore on the wire. Pairs with version 1.2.21's change (low-latency GC mode held only during a real game).

No new P/Invoke: reuses the already-declared `SetProcessWorkingSetSize` + current-process pseudo-handle.

To test: play CS2, close it (or alt-tab away and stay away > 3s), watch LiteSynapse.exe memory drop in Task
Manager a few seconds later and `post-game memory reclaim` appear in the log. Alt-tab out and straight back in -
no reclaim, no hitch. 670 tests.

## 1.2.21: slot-3 self-heal + Snap Tap is its own off-game switch

Three things, all from logs and the version 1.2.19 review:

**Recurring "could not activate slot 3" log spam (fixed).** The seed `onboard.json` shipped `{"3": "CS2"}`,
which told LiteSynapse the user's own profile lived on slot 3. Some mice (the Naga Left-Handed here) do not have a
settable slot 3, so every exit tried to switch back to it, failed three times, and logged `could not switch back`.
Two fixes: (1) the seed is now empty `{}`, so a fresh install discovers the return slot from the real hardware
instead of guessing; (2) `LiveProfile.Restore` now self-heals - if the mouse rejects the remembered return slot it
forgets that slot (file + table) and leaves the mouse on its valid live slot, instead of retrying it forever.

**Snap Tap no longer rides on "Run macros anywhere" (version 1.2.19 review, MAJOR).** Before, turning on Run macros
anywhere armed the *whole* keyboard profile off-game, so Snap Tap's A/D last-input-wins corrupted typing in work
apps ("ad" dropping/swapping a letter). Now Run macros anywhere arms only the arrow-key macros off-game. Snap Tap
off-game is a separate switch, **"Run Snap Tap everywhere too"**, off by default. Snap Tap inside a game is
unchanged (always on when the profile has it).

**Low-latency GC held only during a real game (version 1.2.19 review, MAJOR).** The hook stays armed on the desktop for
Run macros anywhere, and the GC `SustainedLowLatency` mode used to be held the whole time the hook was live - so a
tray session suppressed gen-2 collections for days. Now the mode is held only while a linked game is actually in
front (the hot path is unchanged - during a match it behaves exactly as before); on the desktop the GC is normal.
(Correction: until concurrent GC was turned on after version 1.2.27, .NET ignored this mode, so it never had an effect.)

To test: with a mouse whose slot 3 is unset, start/exit a game - the log no longer repeats the slot-3 error. Bind a
macro to an arrow key, Run macros anywhere ON, Snap Tap everywhere OFF: the macro fires in Notepad but typing "ad"
is untouched. Turn Snap Tap everywhere ON: "ad" now behaves last-key-wins. 670 tests.

## 1.2.19: Run macros anywhere

The whole reason macros "weren't injecting" outside a game: they were only armed while a linked game was the
foreground window (the engine used the keyboard profile only `inGame`), and they were deliberately suppressed on
known desktop apps (browsers, Office, editors) so arrow keys weren't hijacked while typing. So on the desktop and
in work apps, nothing fired. That is by design for the default, but it is not what a one-handed / work user wants.

New **Settings > "Run macros anywhere (desktop and other apps, not just games)"** (off by default):

- ON: the active keyboard profile's macros and Snap Tap arm everywhere - the desktop, work apps, and with a game
  in the background - firing into whatever window is focused.
- Competitive safe still blocks them while an **anti-cheat game is the foreground window** (that is when the input
  would reach it). With CS2 only in the background, the foreground is another app, so nothing is blocked.
- Turning **Competitive safe OFF is the full override** (already warns first): macros then fire even with CS2 the
  front window - though CS2 still ignores injected input there, so it only matters for servers that allow it.
- It never fires in LiteSynapse's own window (the setting is passed as off while LiteSynapse is in front), so the
  macro editor's arrow keys do not trigger a macro.

Note: macro keys are the arrow keys, so ON means an arrow key bound to a macro fires it while you type too - pick
the profile/keys with that in mind. (Expanding the bindable keys is a possible follow-up.)

To test: bind a macro to an arrow key, turn Run macros anywhere ON, press it in Notepad - it types. Open CS2, tab
to Notepad (CS2 in background) - still fires into Notepad. Focus CS2 with Competitive safe ON - blocked. 669 tests.

## 1.2.18: clearer macro / anti-cheat guardrails

From an external review that pushed toward more safety (not evasion). Added the sound parts:

- **Turning Competitive safe OFF now asks first**, with a warning: it lets macros and Snap Tap fire in CS2 and
  other anti-cheat games; use it only on servers that allow them; on official matchmaking / FACEIT the input is
  blocked anyway and trying it risks a kick or ban. Cancel puts the switch back. Turning it back ON never asks.
- **Clearer disclaimer** on the Competitive safe setting and on the macro page: macros are for offline/workshop/
  community servers that allow them, and LiteSynapse cannot tell an official match from a community server, so the
  choice is left to the user per game.

Deliberately NOT added (from the same review): matchmaking detection by window title
(`MainWindowTitle.Contains("CS2 - Competitive")`). CS2's window title is always "Counter-Strike 2" - it never says
"Competitive"/"Matchmaking" - so that check is always false and would give false confidence. There is no reliable
way to tell official matchmaking from a community server outside the game, which is why the guard is per-game, not
per-mode. Keybinds are captured (not typed) so they cannot be invalid, and macro steps are range-checked on import,
so the review's validation points were already covered.

## 1.2.17: zero-spike pass (perf/stability review)

A four-reviewer adversarial pass (input latency, frametime/stutter, stability/leaks, recent-build regressions), each
finding verified against "does it actually cost a frame or crash in-game." The keyboard-hook hot path came back
clean - no per-keystroke allocation, no locks, no logging, pre-JIT'd, nothing crash-prone. Two low-severity but
worthwhile items were confirmed and fixed:

- **GC mode while the hook is live is now SustainedLowLatency, not LowLatency.** LowLatency is meant for a short
  burst: it holds gen-2 off until memory pressure forces one big blocking collection, which would stall the input
  thread. SustainedLowLatency is the mode for a window held open a whole match - gen-2 still runs when it must, but
  concurrently in the background, so it never stops input. (The engine allocates almost nothing in-game, so
  collections are rare either way; this makes the rare one not a stall.) Correction: it had no effect until concurrent GC
  was turned on after version 1.2.27.
- **No full mouse-memory rewrite while a game is in front.** The forced first write after start/reconnect
  (~30 USB control transfers) now waits until no game is the foreground window; while a game is in front LiteSynapse
  only does the cheap slot switch (the records still match across an ordinary reconnect, since onboard memory
  survives unplugging), and the forced re-validation runs when the game leaves the foreground. Removes the one
  device-write burst that could share the mouse's USB endpoint with the game's polling.

No change to the hot path, the power plan or mshidkmdf. 667 tests pass.

## 1.2.16: the sign-in task heals itself - no manual step

Version 1.2.15 stopped the blank window but, if the task had been disabled or changed by hand (e.g. a troubleshooting
script), a plain install did not always turn it back on - the task was treated as "the user turned it off".
Version 1.2.16 fixes that: at every start, if LiteSynapse's own "Start with Windows" setting says on but the task is not
on (disabled, deleted, or changed outside LiteSynapse), it registers the task again. Turning it off still works -
do it from Settings, which is what records the setting. So installing the build is enough; no toggle, now or later.

To test: disable or delete the LiteSynapse-<SID> task by hand, start LiteSynapse, and the task comes back enabled
(log: "the sign-in task was off or changed outside LiteSynapse; registered it again"). Turn it off in Settings and
it stays off.

## 1.2.15: no blank window at sign-in

The "Start LiteSynapse with Windows" task used to flash a blank PowerShell window at every sign-in. That window is
PowerShell: the task launches it (hidden) to verify LiteSynapse.exe before starting it, and -WindowStyle Hidden
hides the console only after it has already appeared. Version 1.2.15 launches the same launcher through
`conhost.exe --headless`, which runs it attached to a console that is never shown, so there is no window at all.
The hash check, the planted-DLL refusal and the .NET-variable scrubbing are unchanged; only the window is gone.
(The app is also built with StartupHookSupport=false, closing the DOTNET_STARTUP_HOOKS vector at compile time.)

LiteSynapse re-registers the task when it updates, and also when it finds an older task that still launches
PowerShell directly, so the fix reaches machines that already had the old task - no manual step needed. If the
task was changed or disabled by hand, toggle Settings > "Start LiteSynapse with Windows" off and on to rebuild it.

To test: with "Start with Windows" on, reboot - LiteSynapse appears in the tray with no blank window. The log
reads `start with Windows: on (sign-in task, as administrator)`. In Task Scheduler the task's action is
`conhost.exe` with `--headless "...powershell.exe" ... -EncodedCommand ...`.

## 1.2.14: macro editor hardening (from the version 1.2.12 review)

Confirmed findings from the adversarial review of the macro editor, all fixed:

- **No silent loss of unsaved steps.** DUPLICATE and IMPORT now ask before discarding an in-progress edit, like
  NEW already did.
- **Macro-list edits take the state lock.** Every change to the macro list and to a profile's macro key binds
  (new / duplicate / rename / delete / save / import) now runs through Service.Edit, under the same lock the tray
  thread and device worker read those lists under, so an edit in the window can never overlap a game-start profile
  apply. (The keyboard-hook hot path was already safe - it reads the engine's own compiled map.)
- **EXPORT writes what is on screen**, including unsaved edits, not the last-saved version.
- **Record dialog buttons** no longer overlap or clip (CLEAR left, DONE and CANCEL right-aligned).

## 1.2.13: import Razer Synapse macros

The macro page's IMPORT now reads Razer Synapse's own macro files, not only LiteSynapse's:

- **.synapse4** - a Razer Synapse 4 export. One file can hold several macros; all of them are imported (profiles
  in the same file are ignored). If the file holds no macro, the message says so.
- **.xml** - a Razer Synapse 3 macro export (one macro).
- **.json** - a LiteSynapse export (MacroEdit.ToJson).

How to get a file out of Synapse 4: open the macro, click the "..." menu next to its name, choose Export, and save
the file. Then in LiteSynapse: MACRO > IMPORT, and pick it. A name that already exists is kept and the import is
added as "name (2)". Keyboard steps and waits come across; mouse-button steps in a Synapse macro are not read yet
(add those with ADD MOUSE).

## 1.2.12: a real macro editor, start-up page fixes, click-swap that lands

- **MACRO page is a full editor now.** Left: your macros, with NEW, DUPLICATE, RENAME, DELETE, IMPORT, EXPORT.
  Right: the selected macro's steps, with RECORD, ADD KEY, ADD MOUSE, ADD DELAY, ADD TEXT, MOVE UP / DOWN,
  REMOVE, SAVE and REVERT. Edits are on a copy; SAVE writes them and makes them live at once, REVERT drops them.
  Double-click a key/mouse step to flip it between press and release, or a wait to change its time. Macros can now
  include mouse-button steps (left/right/middle/back/forward). IMPORT takes a Synapse `.xml` export or a
  LiteSynapse `.json`; EXPORT writes the `.json`. The page shows which key each macro is bound to.
  - Macros are sent through Windows' standard SendInput, so they work in normal programs, offline and on servers
    that allow them; the Competitive-safe toggle still holds them off in anti-cheat games.
- **Start-up page reads shortcuts by what they point to.** A Startup-folder shortcut (GoXLR, MSI Afterburner, ...)
  is judged by its target program's location and signature, not by the `.lnk` sitting in the Startup folder, so a
  normal app no longer shows "Worth a look" just for starting at sign-in. GoXLR, MSI Afterburner and RivaTuner
  (RTSS) now count as HELPING (like Process Lasso and LiteSynapse): FIX ALL HURTING leaves them on.
- **Left/right click swap lands after a reset.** The first mouse write after LiteSynapse starts, and after the
  mouse reconnects, no longer trusts the slot records (Razer Synapse or a driver reset may have changed the
  mouse's memory while LiteSynapse was closed), so a flipped-click profile is written again instead of being
  assumed present. The slot switch now retries up to three times rather than failing on the first miss (the
  "could not activate the slot" error), so the swap is not silently dropped.

To test: MACRO page - NEW makes a macro; ADD KEY / ADD MOUSE / ADD DELAY / ADD TEXT add steps; RECORD captures a
sequence; SAVE makes it live (bind it on the BlackWidow page, press the key in Notepad, the text appears);
EXPORT then IMPORT the `.json` round-trips. Performance > START-UP shows GoXLR / MSI Afterburner as HELPING, not
"Worth a look". A left-handed (swapped) mouse profile comes up swapped after a restart.

## 1.2.11: FIX DEAD RAZER DEVICES, and TURN ON RAZER SERVICES made safe

What happened: with Razer's filter drivers removed (the driver guide) and Synapse still installed, TURN ON RAZER
SERVICES started Razer's services, those installed Razer's driver on the fly, and after the restart the Naga and
the BlackWidow Lite were dead at sign-in (lit for a moment at boot, then dark). A Synapse reinstall did not repair
the device entries; removing Razer's driver and the entries, so Windows set the devices up again on its own
drivers, did (tools/FixRazer2.bat). Version 1.2.11 puts that into the app and closes the door it came through:

- **Performance > RAZER > FIX DEAD RAZER DEVICES**: runs `tools\fix-razer-input.ps1` (the FixRazer2 script,
  checked against the copy built into the exe) in a visible administrator PowerShell window. It lists every Razer
  device entry with Windows' problem code, closes Razer software and LiteSynapse, turns Razer's services, tasks and
  auto-start off, stops Windows from downloading the Razer driver while it works, removes Razer's driver packages
  and the stuck device entries, rescans, waits for Windows' own keyboard and mouse drivers, and ends with a verdict.
  Log: `FixRazer2-log.txt` on the Desktop. LiteSynapse exits a few seconds after starting it (the script needs the
  devices free); start it again afterwards. Never touches mshidkmdf or the power plan.
- **TURN ON RAZER SERVICES** now asks first, and refuses (changing nothing) when Razer's filter drivers are not in
  place - that is when starting the services makes Razer install the driver - or when a Razer device is already
  wedged. The message names the supported way back to Synapse: exit LiteSynapse, reinstall Synapse from razer.com.
- **Start-up check**: every Razer check (at sign-in, and CHECK AGAIN) also asks Windows for the problem code of
  each plugged-in Razer device. A wedged device is logged (`razer devices not working: ...`), shown as a red row
  under Performance > RAZER with Windows' code in words, and announced once from the tray icon.

To test: Performance > RAZER shows no red device row on a healthy PC; press CHECK AGAIN. TURN ON RAZER SERVICES
with Synapse installed and the filter drivers removed says "Not turned on: ..." and changes nothing (the log says
`razer restore: refused`). FIX DEAD RAZER DEVICES asks, opens the PowerShell window, LiteSynapse closes, the
window ends with the green verdict, `FixRazer2-log.txt` is on the Desktop.

## 1.2.10: TURN ON RAZER SERVICES (undo the cleanup)

Performance > RAZER now has a **TURN ON RAZER SERVICES** button next to TURN OFF, so anything LiteSynapse disabled
can be put back if you want to run Razer Synapse again:

- Re-enables Razer's sign-in autostart, the Razer services (Game Manager to automatic, the rest to demand-start,
  each started) and the upgrade task. One UAC prompt.
- It only restores what LiteSynapse turned off - it installs nothing and never touches the filter drivers. Razer
  Synapse has to be installed for the services to exist; a Synapse reinstall is the complete restore.
- It does not add anything to LiteSynapse's own input path. Running Synapse again is what brings Synapse's
  behaviour back.

## 1.2.9: upgrade-path hardening (from the version 1.2.7 review)

No change for a normal upgrade; these cover the edges an adversarial review found:

- A 1.2.6 copy that was installed into a chosen folder (its data beside the exe) now has its profiles copied over,
  instead of Setup seeding the bundled ones. The old per-user Apps & features entry is always removed, so the list
  never shows two LiteSynapse entries.
- Only LiteSynapse's own DLLs are deleted from an old install folder, never every DLL in a shared folder.
- Uninstalling with "delete my profiles" leaves no empty %LOCALAPPDATA%\LiteSynapse folder behind.
- The Options page names the data folder instead of saying "this folder".
- Running the test suite no longer touches the real %LOCALAPPDATA%\LiteSynapse\data folder (it uses its own).

**CS2 jumpthrow:** Valve's August 2024 update blocks automated jumpthrow (macro or bind) on official servers - that
is why the macro reads "Windows took 0 of 8" in CS2. Use a one-key jump bind (`bind "mouse5" "+jump"`) and release
the grenade by hand; the macro stays for offline practice (Competitive safe OFF).

## 1.2.8: RESYNC MOUSE undoes everything Synapse changed

Version 1.2.6's RESYNC MOUSE only wrote the slot again, and the tilt stayed swapped: Razer Synapse also remaps the buttons
through Razer's filter driver (live while it runs, and in what it leaves in the driver), which the mouse's memory
cannot override. RESYNC MOUSE now, in order:

1. Closes Razer Synapse if it is running (RazerAppEngine and the rest) and turns its start with Windows off.
2. Restarts the Naga's and the BlackWidow's USB devices, so the filter driver starts afresh (pnputil
   /restart-device, else disable and enable). Mouse and keyboard drop out for a second or two.
3. Puts the mouse back in normal mode, drops every slot record and writes the active profile again.

The message after it says what it did. If Windows could not restart the mouse, it says so: unplug it, plug it back
in and press RESYNC MOUSE again. A restart of Windows clears the filter driver too.

## 1.2.7: installed in Program Files, profiles in your AppData

LiteSynapse runs as administrator (version 1.2.6), so its program files now live where only an administrator can change
them: `C:\Program Files\LiteSynapse`. Your profiles, settings and log move to `%LOCALAPPDATA%\LiteSynapse\data`
(Settings > OPEN CONFIG FOLDER opens it).

**What to check first:** after installing, your profiles, games and macros are all there, the tilt buttons and
macros work, and LiteSynapse starts at sign-in.

- Setup copies your profiles from the old per-user install (`%LOCALAPPDATA%\Programs\LiteSynapse\data`) into
  the new folder - nothing already there is overwritten - then removes the old program files and its Apps &
  features entry. The old `data` folder is kept as a backup; delete it once you have checked your profiles.
- If Setup could not copy them, LiteSynapse does it itself on its first start (from the old install, a `data`
  folder next to the exe, or `%APPDATA%\LiteSynapse`).
- The sign-in task is registered again for the new path. Apps & features lists LiteSynapse for the machine.
- There is no folder choice in Setup any more: Program Files is the point.

## 1.2.6: LiteSynapse runs as administrator, so macros reach CS2; RESYNC MOUSE

**Tilt left / right swapped after opening Razer Synapse:** Synapse writes its own profiles into the Naga's memory
and can leave it in driver mode. LiteSynapse still had slot 1 recorded as "CS2", so it switched to it without
writing ("switched, no write") and the mouse ran Synapse's version. Fixes:

- **Settings > RESYNC MOUSE** drops every slot record, puts the mouse back in normal mode and writes the active
  profile, lighting and DPI again. Press it whenever Synapse has been opened.
- When LiteSynapse sees Synapse running, it drops the slot records by itself, so the next profile switch writes the
  slot again instead of trusting what Synapse left.

**Security, since it now runs as administrator:**

- The sign-in task does not start LiteSynapse.exe directly. It starts Windows PowerShell from System32 with a short
  command (only .NET calls, no modules) that clears DOTNET_/COMPlus_/CORECLR_/COREHOST_/COR_ variables, refuses
  to start if any DLL sits next to LiteSynapse.exe, checks the exe's SHA-256 against the one registered, and only
  then starts it. A console window may flash for a moment at sign-in.
- One task per Windows account (`LiteSynapse-<SID>`), normal priority (4), not startable on demand.
- Windows tools are started by full path (explorer, control, cmd, ping), cmd without AutoRun, DllImports only from
  System32, .NET startup hooks off, and the Razer driver guide script is checked against the copy built into the
  exe before it runs.
- The installer opens the .NET download page through Explorer (not as administrator), does not hang when .NET is
  missing, and the uninstaller removes the sign-in task even if LiteSynapse itself cannot run.
- Still to do (version 1.2.7): install into Program Files, so the program folder is not writable without administrator
  rights at all. Until then the hash check above is what protects the sign-in task.

**Why:** version 1.2.5's log showed every macro firing and Windows refusing every key it sent
(`macro "W Jumpthrow": Windows took 0 of 8 key events (error 0)`). Windows only lets a program send keys into a
window whose program has the same rights or fewer. Running as administrator, LiteSynapse can send keys into any game.

**What to check first:** install (one UAC prompt), play CS2, press Up and Right arrow, then read the log in Settings.
The macro lines should now say `Windows took 8 of 8` / `6 of 6`.

- LiteSynapse always asks for administrator rights. Opening it from the Start menu or desktop shows a UAC prompt.
- **Start with Windows** is now a Task Scheduler task called "LiteSynapse" that starts it at sign-in with those
  rights, with no prompt. An older "Run" entry is moved over on first start. It does not show in Task Manager's
  Startup apps any more, and Settings' switch turns it on and off.
- The installer runs as administrator too: it has to close an elevated LiteSynapse and register or remove the task.
  Uninstalling removes the task.
- The version and build are in the title bar, next to GENERAL in Settings, and at the top of every session in the log
  (`LiteSynapse 1.2.6 started`).
- On a standard (non-admin) Windows account, the UAC prompt asks for an administrator's password and LiteSynapse then
  runs as that account, with that account's profiles. This build is meant for an admin account.

## 1.2.5: your power plan is left alone, Competitive safe is easy to find, macros are logged

**What to check first:** open CS2 (offline practice), press **Up arrow** and **Right arrow** a few times, leave CS2,
then open Settings and read the log. Send the lines that start with `keyboard hook on:` and `macro "`.

- `keyboard hook on: macros Up arrow = W Jumpthrow, Right arrow = Jumpthrow; ...` means the macros were armed.
- `macro "W Jumpthrow": Windows took 9 of 9 key events` means LiteSynapse sent the whole macro and Windows took it.
  If CS2 still does nothing, the numpad binds in your CS2 config are what to look at next.
- `took 0 of 9 ... (error 5 ...)` means Windows blocked the keys: the game runs as administrator and LiteSynapse
  does not.
- No `macro "` line at all after pressing the arrows in CS2 means the key press never reached the macro.

### Power plan: read only

- LiteSynapse never creates, switches, edits or deletes a power plan any more - not from the Windows page, not from
  FIX ALL, not from the Device page. Switch between your FR33THY / Frequency / FPSHEAVEN plans as you like; the row
  reads whichever plan is active by what it sets (CPU minimum, core parking), not by its name.
- USB selective suspend on the Device page is read only too (it lives inside the plan).
- **Process Lasso on a 7950X3D:** when Process Lasso is running, either plan reads **EITHER IS FINE**, because
  Process Lasso can keep the game on the cache cores if it has a CPU rule for it. Without Process Lasso, a
  dual-chiplet X3D wants core parking (Balanced), and a plan with it off reads HURTING.
- **AMD 3D V-Cache optimizer** (7950X3D only, read only) says whether AMD's service is installed and running.
- LiteSynapse never sets CPU affinity, CPU sets or a priority class on itself or on games, so it never fights
  Process Lasso's rules.

### Competitive safe

- First row of Settings, and the Settings page scrolls if the window is short.
- Also on the BlackWidow page's Macro keys card, right under the arrow keys. When it is ON, both keyboard cards say
  in orange that macros and Snap Tap are off in CS2.

### Services

- A service Windows refuses to change (Delivery Optimization is protected even from administrators) says so on its
  row and points to the Windows-page switch that turns off its uploading. After APPLY, rows that were tried are no
  longer left queued as "APPLY 1 CHANGE(S)".

### Log

- PowerShell progress messages (the screens of `#< CLIXML ... Preparing modules for first use`) are switched off at
  the source and no longer logged.

## 1.2.4: a Performance tab that says ON/OFF and HELPING/HURTING, and reads back what is set

**What to check first:** open Performance > WINDOWS on your already-tuned PC (builds up to 38: press **CHECK AS ADMIN**
once).
Most rows should read **ON · HELPING** (green). Anything that reads **HURTING** (orange) is something your
optimizer did not set, or set differently - read the row before switching it.

### The Performance tab, simplified

- Every row names the thing itself ("Pointer acceleration", "Print Spooler", "Steam") and has **one badge**:
  whether it is **ON** or **OFF**, and whether that is **HELPING** or **HURTING** performance. A security
  feature left on reads **SAFE DEFAULT**; something Windows will not tell an ordinary account reads
  **CAN'T TELL** (until CHECK AS ADMIN read it, in builds up to 38).
- The **switch** on the right shows the side it is on. Flip it (click the switch or the badge) and the row
  says what will happen - "Will turn OFF when you press Apply - that helps performance" - outlined in the
  colour of where it is going. Nothing changes until **APPLY**; **CLEAR** drops the flips.
- **FIX ALL HURTING** flips only rows marked safe. "Use with care" rows (Bluetooth, controllers, the
  keyboard's media keys) read **YOUR CHOICE**, and those and security trade-offs are never flipped for you. A
  service that only starts when asked and is not running reads **EITHER IS FINE**; flipping it OFF says there is no
  speed gain.
- The count next to each page's title says how many rows are hurting, your choice, helping and can't tell.
- Switching a setting or service back puts back what this PC had before LiteSynapse changed it, when that was
  recorded; otherwise the Windows default.
- Process Lasso and LiteSynapse at sign-in read HELPING when on.

### "It doesn't recognise if it went through"

- Eight settings are commands with no readable value and always read blank. They are now read where
  Windows allows it (power plan, hibernation, Nagle, NIC power saving, DEP, HPET), read with administrator
  rights by **CHECK AS ADMIN** (CHECK AGAIN after version 1.2.27) and at the end of every APPLY (dynamic tick, HPET, DEP, TCP auto-tuning),
  and otherwise show what LiteSynapse last set, saying so.
- A setting that needs a restart and was changed this session says "takes effect after a restart".
- Values another optimizer chose that are as good as ours count as applied (for example a priority of 2A
  hex), and any low-latency power plan is recognised by what
  it sets, not by its name. Windows' own defaults for missing values are understood (Game Mode reads ON on
  a stock PC).
- Start-up entries you turned off in Task Manager - including machine-wide ones and Startup-folder
  shortcuts - read OFF.
- The Device page lists the mouse and keyboard without admin rights, reads them back in the same admin
  run that changes them, and had CHECK AS ADMIN up to version 1.2.27.
- The result line under the buttons names what did **not** change first, then the restart notice.

### Your CPU (Ryzen 9 7950X3D)

AMD's V-Cache driver keeps games on the cache chiplet by parking the other one, which needs Windows'
**Balanced** plan with core parking, **Game Mode ON**, and Xbox Game Bar recognising the game. So on this PC:

- **Low-latency power plan** helps **OFF**. A plan that turns core parking off - LiteSynapse's, Ultimate or
  High performance, and most optimizer plans - reads ON · HURTING. If your optimizer set one, switching this
  row OFF puts Balanced back. (USB selective suspend can still be turned off on the Device page.)
- **Game Bar background recording** is only about the "record what happened" option, which Windows ships off.
  When all Game Bar recording is blocked, its row says so and a "Game Bar recording blocked" row undoes that.

### Rows that changed meaning

- **Priority separation** at the Windows default reads ON · HELPING: stock Windows already favours the
  program in front, and 26 hex schedules the same as the default 2. It is one-way: there is nothing worse
  to switch it to.
- **0.5 ms timer** and **Nagle off** are "use with care" now, so FIX ALL leaves them alone. The timer is
  PC-wide (more wake-ups, more power); Nagle only touches TCP, and CS2's game traffic is UDP.
- **Services** say when a disabled service is still running until the next restart, and an on-demand
  service that is not running says so instead of reading as a problem. Defender, System Guard and
  Hyper-V host services are "use with care".
- Power plan OFF puts Balanced back (not the plan you had before), and NIC power saving ON puts
  back the adapter's own values, saved before the change.

### Fixed from the whole-app audit

- **Tray panel:** closing it no longer forces a full memory clean-up (a blocking pause) when you click
  straight back into CS2. Memory is released only after the main window closes and never with a game in front.
- **Input:** the first Snap Tap or remap of a session no longer builds code on the hook thread; a Naga
  side button held while alt-tabbing in no longer sticks; Print Screen and Pause send the right key; the
  key-capture box records right-hand Shift/Ctrl/Alt correctly. Only the input threads opt out of power
  throttling now, not the whole app.
- **Devices:** DPI change then revert could leave a game running the old DPI from a stale slot record.
  Game start no longer re-sends lighting already in the slot, a refused lighting zone is not retried, and
  a pre-write stops if a game comes to the front. Resume re-syncs once, not twice. Keyboard brightness goes
  through the device worker, and alt-tabbing out for a moment no longer re-sends keyboard lighting.
- **Files:** settings, profiles, games and onboard slot records are written atomically with a backup;
  a corrupt file is kept aside and the backup loaded, instead of your games list being replaced with defaults.
  "Switch profiles automatically" is saved. RELOAD CONFIG reloads settings too. Program names typed under
  Edit programs are cleaned up ("cs2" becomes cs2.exe; a full path becomes the file name).
- **Leaks:** window and calibration icons, tooltips, dropdowns and menus are freed; process handles are
  disposed; the log view reads only the last 64 KB and only when the Settings page is visible.
- **Tray:** the icon retries if Explorer was not ready at start-up; double-click opens the window
  instead of flashing the panel; Exit closes the window cleanly. Closing calibration early keeps your
  old calibration.
- **Window:** the BlackWidow page no longer shows the wrong profile as active; a disabled switch looks
  disabled; clicking an open dropdown closes it.
- The elevated script no longer fails when a big selection exceeds Windows' command-line limit, and
  PowerShell quoting escapes curly apostrophes (a user name like O'Brien, or a crafted file name).

### Recommendation: turn on Competitive safe

Settings > **Competitive safe** is off by default. On official Valve servers or FACEIT, turn it on: it
keeps Snap Tap and macros out of anti-cheat games. Leave it off only for offline practice.

Nothing here was seen on a real screen before shipping (it was built on Linux). A screenshot of anything
clipped or wrong is the fastest fix.

## 1.2.3: latency audit, bug check, modern look

**What to check first:** the window looks different (below), and nothing about play should feel different
at all. If anything about input timing changed, that is a bug: say so.

- **Latency audit of the input path.** Injected keys no longer make a win32k round trip each for their
  scan code (cached per key); Snap Tap is six flags instead of three hash sets; the hook-path lists are
  sized up front; tiered compilation is off, so there is no JIT burst a few seconds into the first match.
  No timer runs while a game is in front, and the window's full memory clean-up is skipped when it closes
  because a game came to the front.
- **Settings: two switches were hidden.** "Close this window when a game starts" was cut in half and
  "Competitive safe" was below the bottom of its card. Both are visible now. Check they are there.
- **GDI leak fixed.** The macro list and two badges made a font every time they painted and never gave it
  back. Every paint-time font is now made once and reused.
- **Maximized is remembered** even when you maximize after opening and then close from the taskbar.
- **Modern look**, all drawn by the same code as before, so no new cost per frame and no animation timers:
  - Windows 11: rounded window corners, and a title bar and border in the app's own dark colours instead
    of the system accent. Windows 10 keeps the dark title bar and ignores the rest.
  - Cards are rounded with a hairline edge; the two home cards light their edge under the pointer.
  - Buttons are filled surfaces with a hairline edge; toggles are Windows 11 style (outlined when off).
  - The selected top tab has a short green bar along its bottom instead of a green box around it.
  - Rounded drop-downs with a thin chevron, rounded choice buttons (the chosen one tinted green),
    rounded checkboxes with a tick on the Performance tab.
  - The tray flyout has rounded corners on Windows 11; dialogs get the dark title bar.

None of the look was seen on a real screen before shipping (it was built on Linux). If anything is clipped,
misaligned or hard to read, a screenshot of it is the fastest fix.

## 1.2.2

Version 1.2.2 is the first build with **no WebView2**. The window is WinForms throughout, which is the
change to look at first: if frame times in CS2 were worse with the window open before, they should not be now,
because nothing renders a browser any more.

## What changed in this build

- **WebView2 is gone.** The bridge layer, the HTML window and the WebView2 package are all removed, so the
  app no longer starts browser processes or keeps a browser cache. The exe is ~1.9 MB and the installer no
  longer looks for the Edge runtime.
- **New Performance tab** with five pages, each a list of things to tick:
  - **Razer** - what Razer's software left behind, plus the three elevated clean-up steps.
  - **Device** - whether Windows may power the mouse and keyboard down.
  - **Windows** - 34 settings, each with its own checkbox, its source, and what it costs.
  - **Services** - Windows services worth turning off, and turning back on.
  - **Start-up** - what starts with Windows, what holds a connection, and a Defender scan.
- **Every setting goes both ways.** There is no "apply everything" and no "put it all back": tick what you
  want and press "Turn ticked on" or "Turn ticked off". Each row shows the state the PC is in now.
- **Settings come from named sources** - FR33THY's Ultimate guide, Chris Titus's WinUtil, or Microsoft's own
  documentation - and the row says which. Where a guide and the Windows default disagree, the guide's value is
  offered as an option rather than called harmful; where it gives up security, the row says exactly what.

## Three bugs from the 1.1.9 logs, fixed

1. `device tuning: 0 device key(s)` - the USB power settings never reached the mouse. The old code walked
   `HKLM\SYSTEM\CurrentControlSet\Enum\USB`, whose ACL grants read to SYSTEM only, so an administrator got
   nothing and the loop silently found no devices. It now uses WMI (`MSPower_DeviceEnable` /
   `MSPower_DeviceWakeEnable`), which is what Device Manager's Power Management tab uses.
2. `razer check (tasks): Security_RegistryPermission` on every check - the scheduled-task walk called
   `GetSubKeyNames()` outside its try, so one branch of the task cache that only SYSTEM may list aborted the
   whole walk. Unreadable branches are skipped now, and the readable ones are reported.
3. `system scan: start-up "" turned off` - a Run key's own unnamed default value was being listed as a
   start-up entry. It is skipped.

## Also in this build (found by reviewing the new code, not reported)

- The risky-change confirmation was backwards for services: the green "turn ticked off" button disabled
  Defender, the firewall or Windows Update with no confirmation, while turning them *back on* warned about
  giving up security. Which direction costs something is now decided per row.
- The settings list could not be scrolled to its last two rows until the window was resized.
- Any mouse button ticked a row, so a reflex right-click selected one silently.
- The mouse wheel stopped scrolling the list after the first tab switch.
- Several steps reported a failure for something that worked: a `bcdedit /deletevalue` on a value that was
  never set, a `powercfg /delete` on a plan that is not there, and any .NET call that followed an
  `sc.exe stop` on an already-stopped service.
- `KeyboardDelay` was being written as a DWord; Windows ships that value as `REG_SZ`, so the setting was
  being ignored.

## Round 3 (the code that writes to your registry as administrator)

- **Id routing.** A start-up entry's id is a Run value name, which any program can choose without admin
  rights. A value named `accel` made "Pointer acceleration off" report "already like that" without applying
  it; one named `Spooler` made ticking that service disable a start-up program you never ticked. The kind of
  thing now travels with the id.
- **The power plan set three timeouts on the wrong plan.** `powercfg /change` edits whichever scheme is
  *active*, and the activate step ran last - so on a first run the monitor, standby and disk timeouts landed
  on Balanced. Your Balanced plan was left unable to sleep with nothing to put it back.
- A script that timed out or never started was reported as complete success.
- "Network throttling off" could never read back as applied (the write narrowed 0xFFFFFFFF to -1, the read
  did not).
- "Pointer speed at the middle notch" never took effect immediately: the two arguments to
  `SPI_SETMOUSESPEED` were in the wrong slots, so it asked for speed 0.
- `Disable-MMAgent` failures were swallowed and counted as applied.
- A registry delete that Windows *refused* was counted as success.
- HKCU values inside admin-only settings were written by the elevated process, so on a standard-user account
  they landed in the elevating administrator's profile.
- Five per-user services (OneSyncSvc and friends) cannot be stopped by name; their rows now say the change
  takes effect at the next sign-in.
- The Auto HDR preference was being wiped: `DirectXUserGlobalSettings` is one value holding a list Windows
  also writes to, and it was being overwritten wholesale.
- The Razer scheduled-task walk guessed "enabled" from a value that is not that flag, so some tasks were
  silently dropped from the clean-up.
- One unreadable Run value discarded the entire start-up list.

## Three things the WebView2 removal had dropped, now back

- **The window closes again when a linked game comes to the front.** This is the one that matters: a window
  on top of a game costs frames. Settings has the switch.
- **Window size and maximized state are remembered**, scaled for the display and clamped to the work area.
- **"Competitive safe" is a toggle again.** It was still gating macros and Snap Tap but had no UI at all, so
  it could only be changed by hand-editing `settings.json`.

The accent colour is deliberately not coming back - the window has one theme now.

## Checks to run on the hardware

1. Open the window, switch through every tab, and watch frame times in CS2 with the window open. This is the
   whole point of the build.
2. Performance > Device: both devices should be listed by name. Tick them, press "Keep ticked awake", and
   confirm in Device Manager that "Allow the computer to turn off this device to save power" is now clear.
3. Performance > Windows: tick "Pointer acceleration off" and press "Turn ticked on" - this one needs no UAC
   prompt. Then tick it again and press "Turn ticked off" and check the Windows mouse dialog follows both ways.
4. Performance > Services: turn one safe service off (DiagTrack), confirm it in services.msc, then turn it
   back on and confirm it returns to Automatic and running.
5. Performance > Start-up: the list should match Task Manager's Startup apps, and turning one off should show
   as Disabled there.
6. Anything in the Security trade-offs group should ask you to confirm by name before it applies - and on
   the Services page, the confirmation should appear when turning something **off**, not on.
7. Performance > Windows: scroll to the very bottom of the list. The last rows of the last group should be
   reachable without resizing the window. Hover the list and use the wheel after switching pills a few times.
8. Start a linked game (CS2) with the window open: the window should close by itself. Then turn
   "Close this window when a game starts" off in Settings and check it stays open.
9. Resize the window, close it, reopen it: it should come back the size you left it.

## Windows limits your network while a game runs

This is the big one and it is on by default on every Windows PC.

While any multimedia app is running (a game counts), Windows' multimedia scheduler **limits all other network
traffic to about 10 packets per millisecond**, and **keeps 20% of the CPU back** for background work. Two
registry values under `Multimedia\SystemProfile` control it: `NetworkThrottlingIndex` and
`SystemResponsiveness`. Both are documented by Microsoft, and both are in **Settings → Performance → Device
latency** now:

| Row | Default | What LiteSynapse sets |
|---|---|---|
| Network limit while gaming | ~10 packets/ms | Off |
| CPU kept for background work | 20% | 10% |

"Set up for lowest latency" now does these two as well as the mouse ones. This is the setting most likely to
explain a game feeling laggy while something else is using the connection.

## Harmful settings from other tools

New card in **Settings → System scan**. Optimizer guides and YouTube scripts leave settings behind that make a
PC *worse*. LiteSynapse finds them and puts the Windows default back. It never sets any of them.

| Found | Why it is bad |
|---|---|
| CPU security fixes turned off | Spectre/Meltdown protection off for a few frames. Any program can read memory it should not, passwords included. |
| User Account Control turned off | Nothing asks permission before changing the PC. Gains no performance at all. |
| Thread priority changed | `Win32PrioritySeparation` set to 26, 38 and the like. Usually makes frame pacing worse. |
| Mouse or keyboard queue size changed | Smaller buffers do not lower latency, and they drop input when the PC is busy. |
| Global timer resolution forced | Gives every program the 1 ms timer, raising interrupts and power use system-wide. |
| Desktop compositor test mode | An internal debug switch left on in the window compositor. |
| csrss.exe priority changed | Raising a core Windows process' priority starves the rest of Windows. Known cause of stutter. |

The repair also clears the boot-time overrides these guides love — `useplatformclock`, `useplatformtick`,
`disabledynamictick`, `tscsyncpolicy`. Modern CPUs keep better time on their own; forcing these makes timing
worse. They need administrator rights even to read, so they are not listed, but the repair clears them
whenever you tick anything.

Every entry says what it does to your PC now and exactly what it will be set back to. Nothing is deleted and
no new tweak is applied; each step restores a Windows default.

## Install

1. Run `LiteSynapse-Setup-1.1.9.exe`. It keeps your profiles, games and macros.
2. Quit Razer Synapse fully.

## Checklist

| # | Try this | Expected |
|---|---|---|
| 1 | **Settings → Performance → Check now** | Two new rows: network limit and CPU kept for background work |
| 2 | **Set up for lowest latency** | The dialog now lists those two as well |
| 3 | Afterwards, re-check | Both read Off / 10% |
| 4 | **Settings → System scan → Scan now** | The "Harmful settings from other tools" card appears |
| 5 | If it finds nothing | Good — nothing has messed with your PC. The card says so. |
| 6 | If it finds something | Read the reason, tick it, **Repair selected**, restart |
| 7 | Everything from version 1.1.8 | Unchanged |

**Don't test Snap Tap or macros in Valve matchmaking or FACEIT.**

---

# LiteSynapse 1.1.8: System scan

New tab: **Settings → System scan**. It looks at everything that starts with Windows, the background services
worth turning off, and what is using your connection — and lets you switch things off from one list.

## First, what it is not

**LiteSynapse is not an antivirus and never calls a file a virus.** A homemade "this looks like malware"
guess is worse than useless: it is wrong often enough to make you switch off something you needed, and it
makes you feel covered when you are not.

So the scan reports **facts** and hands the verdict to the real thing:

- where a program lives
- whether it carries a digital signature, and whose name is on it
- whether it starts itself

Three of those facts make something **worth a look**, shown with an orange tag:

| Tag | What it means |
|---|---|
| Starts from a temporary or downloads folder | Normal programs do not do this. Very common for things you did not install on purpose. |
| Carries no digital signature | Windows cannot tell you who made it. |
| Its program file is gone | A leftover entry that does nothing. |

Every flagged item gets a **Check** button that runs a real **Microsoft Defender** scan of that exact file and
tells you what Defender said. Defender decides; LiteSynapse does not.

The card also shows whether Defender's real-time protection is on.

## Network, upload and download

- **Windows Update uploads.** Windows ships with Delivery Optimization sharing updates with other PCs — on
  your network, and in some settings **with strangers on the internet**. It uses your upload, which is what
  makes a game feel laggy while Windows is busy. The scan shows the mode in plain words and can set it to
  "download from Microsoft only, upload nothing".
- **What is on the network right now.** Anything holding a connection gets a **network** tag, so you can see
  which of your start-up programs is actually talking.
- **Known background uploaders** are listed by name: Google and Adobe updaters, NVIDIA telemetry and
  container, Steam, Epic, Dropbox, OneDrive, Google Drive, Creative Cloud, Discord, Razer.

## What it can turn off

Only two kinds of things, and nothing else is ever offered:

- **Start-up entries for your account.** Turned off exactly the way Task Manager's Startup apps does. No
  administrator prompt, and you can turn them back on in Task Manager.
- **Services from a fixed allowlist**: telemetry (DiagTrack, dmwappushservice), SysMain, Windows Search, the
  three Xbox services and the Print Spooler. Each row says what it costs you *and what you give up* — the
  Xbox ones break Game Pass, the Spooler breaks printing, and the list says so before you tick it. They are
  set to Disabled, not removed; services.msc puts them back.

Anything not on that allowlist is not shown a button, so the scan cannot talk you into breaking Windows.
There is a test that asserts the allowlist never contains Defender, the firewall, networking, audio, event
log, Windows Update or the HID stack.

## Install

1. Run `LiteSynapse-Setup-1.1.8.exe`. It keeps your profiles, games and macros.
   - SmartScreen: **More info → Run anyway**.
2. Quit Razer Synapse fully.
3. Click **Finish** with "Launch" ticked.

## Checklist

| # | Try this | Expected |
|---|---|---|
| 1 | **Settings → System scan → Scan now** | A second or so, then the lists fill in |
| 2 | Read "Starts with Windows" | Matches Task Manager's Startup apps, with publisher and path added |
| 3 | Anything tagged **Worth a look** | Read why. Press **Check** to have Defender scan that file |
| 4 | Read "Windows Update uploads" | Says whether Windows is uploading updates to other PCs |
| 5 | Tick a start-up entry you don't want, then **Turn off selected** | Lists what you lose, then turns it off with no UAC prompt |
| 6 | Open Task Manager → Startup apps | That entry shows as Disabled |
| 7 | Tick a service (e.g. telemetry) and the Windows Update uploads box | One UAC prompt, then both are off |
| 8 | **Scan again** | The changes show up |
| 9 | Everything from version 1.1.7 | Unchanged |

**Don't test Snap Tap or macros in Valve matchmaking or FACEIT.**

## Undoing anything

- Start-up entries: Task Manager → Startup apps → Enable.
- Services: services.msc → the service → Startup type → Automatic or Manual → Start.
- Windows Update uploads: Settings → Windows Update → Advanced options → Delivery Optimization.

**Settings → Open config folder** opens `%LOCALAPPDATA%\Programs\LiteSynapse\data`. Send me `log.txt`.

---

# LiteSynapse 1.1.7: Razer off for good, and the mouse at its fastest

Settings → Performance now has two cards: **Device latency** (new) and **Razer leftovers** (wider).

## Device latency (new card)

It checks the five Windows settings that put delay between your hand and the game, and one button fixes
all of them:

- **Background raw-input cap.** Windows limits mouse messages to programs behind the game so they cannot make it
  stutter; the game in front always gets every report. Leave it on. Older builds turned it off
  (`RawMouseThrottleEnabled` = 0), and FIX ALL HURTING now removes that value.
- **Mouse acceleration** ("Enhance pointer precision"): the same hand movement travels a different distance
  depending on how fast you move it, so aim is not repeatable. Turned off.
- **Pointer speed.** Anything but the middle notch (6 of 11) makes Windows scale the mouse's counts, which
  throws movement away or doubles it. Put back to the middle.
- **USB power saving** on the Naga and the BlackWidow: Windows may put them to sleep, and the first movement
  after a quiet moment waits for the device to wake. Turned off per device.
- **USB selective suspend** in the power plan: the same thing, plan-wide. Turned off.

The first three are settings of your Windows account and apply at once, no administrator prompt. The two USB
ones ask for administrator permission once. Everything can be set back in Windows' own Mouse settings, Device
Manager and Power Options; the dialog lists exactly what it will change before you agree.

Two of your own notes are already covered: maximum polling rate is on the Mouse → Performance page, and the
DPI advice (400 at 1080p, 800 at 1440p, 1600 at 4K) is your call per profile.

## Razer leftovers (wider)

"Turn off Razer services" now covers everything Razer leaves running, not just part of it:

- **Any Razer service**, found three ways: its program sits in a Razer folder, or it is named `Razer…`, or
  it is the CPUID driver. That picks up Chroma SDK Server and Service, Razer Central, the Synapse service,
  RazerExperienceService, the elevation service, haptics — wherever they were installed.
- **Network.** Services known to listen (Chroma SDK, Central, Synapse, updaters) are marked **network** in the
  list. A new row counts the **Windows Firewall rules** that let a Razer program through, and the clean-up
  removes them. After that, nothing Razer can reach the network or accept a connection even if it comes back.
- **Every Razer scheduled task**, not only the upgrade one. They are found by reading the task cache, so
  nothing is started to look for them.

## Also in this build

The optimization work from version 1.1.6 is in here too: one command to the mouse per game switch, repeated
foreground events cost nothing, device work below your game's threads, and memory given back when the window
closes.

## Install

1. Run `LiteSynapse-Setup-1.1.7.exe`. It keeps your profiles, games and macros.
   - SmartScreen: **More info → Run anyway**.
2. Quit Razer Synapse fully (tray icon → **Quit**).
3. Click **Finish** with "Launch" ticked.

## Checklist

| # | Try this | Expected |
|---|---|---|
| 1 | **Settings → Performance → Check now** | Both cards fill in |
| 2 | Read the **Device latency** rows | They match what Windows actually has (check Mouse settings and Device Manager) |
| 3 | **Set up for lowest latency** | Lists what it will change, one UAC prompt, then reports what is off |
| 4 | Afterwards: Windows Mouse settings | "Enhance pointer precision" off, speed at the middle notch |
| 5 | Afterwards: Device Manager → the Naga → Power Management | "Allow the computer to turn off this device" unticked |
| 6 | Look at **Other Razer services and tasks** | Lists the services with a **network** tag on the ones that listen, plus any Razer scheduled task |
| 7 | **Turn off Razer services** | Disables them all, disables the tasks, removes the Razer firewall rules |
| 8 | Re-check | Everything reads Off / Blocked / None |
| 9 | Sign out and back in, then play | Report whether it feels different |

**Don't test Snap Tap or macros in Valve matchmaking or FACEIT.**

## If something goes wrong

Everything here is reversible in Windows:
- Mouse settings: Settings → Bluetooth & devices → Mouse → Additional mouse settings → Pointer Options.
- Device sleep: Device Manager → the device → Power Management.
- USB selective suspend: Power Options → Change plan settings → Advanced → USB settings.
- Razer services: services.msc (set back to Automatic or Manual), Task Scheduler, and Razer's installer
  re-creates its firewall rules.

**Settings → Open config folder** opens `%LOCALAPPDATA%\Programs\LiteSynapse\data`. Send me `log.txt`.

---

# LiteSynapse 1.1.6: the optimization pass

Version 1.1.6 is about doing less: fewer commands to the mouse, less work when a game comes to the front, and less
memory held while you play. Nothing about how you use it changed.

## Fewer commands to the mouse

Switching into a game used to send up to nine commands to the Naga right as the game took the foreground
(read the slot, switch it, set DPI, set the polling rate, then six lighting commands). It now sends **one**:
the slot switch.

- The slot already stores its own DPI, and the slot LiteSynapse switches to was written with this profile, so
  the DPI command is not needed. LiteSynapse just remembers the value.
- The polling rate is not part of a slot (its command carries no slot number), so a slot switch cannot change
  it and it is no longer re-sent afterwards.
- The lighting is already in the slot too (version 1.1.5 stopped re-sending it after a switch).

So an alt-tab into CS2 and back is about 10 ms of USB traffic instead of about 90 ms, and none of it lands
while the game is loading its first frames.

## Less work while a game runs

- **Repeated foreground events cost nothing.** Windows sends "a new window is in front" again for the same
  window (a game re-focusing itself, an overlay closing). LiteSynapse now recognizes that with two cheap calls
  and stops there, instead of opening the game's process, reading its path and matching it against your 47
  rules every time.
- **Device work runs below your game.** The thread that talks to the mouse and keyboard was at normal
  priority; it is now below normal. It waits on USB rather than using the CPU, so it can never take time from
  a frame.
- **The tray tooltip is only rewritten when its text really changes** (it used to be rewritten on every
  change the window made, including dragging a lighting slider).

## Less at start-up and less memory

- The Razer leftovers check used to walk every Windows service and start `schtasks.exe` five seconds after
  sign-in, which is exactly when you might be launching a game. That part now waits until you open the
  Settings → Performance page. The quick checks still run at start-up, so the warning dot still appears.
- When the last window closes, LiteSynapse gives its memory back to Windows instead of holding what the
  window needed for the rest of the session. It skips this while a game profile is live, so it can never
  pause anything.
- The app is built with the workstation garbage collector, no ETW plumbing and no hot-reload support: a
  smaller, quieter process.

**At rest LiteSynapse wakes for nothing.** Every thread waits on an event: no polling loop, no timer, no
periodic check. It runs only when a window comes to the front, a key is pressed with a profile live, a device
is plugged in, or you use the window.

## Install

1. Run `LiteSynapse-Setup-1.1.6.exe`. It closes the running LiteSynapse, replaces the old build and keeps your
   profiles, games and macros.
   - SmartScreen says "Windows protected your PC" because the app isn't code-signed: **More info → Run anyway**.
2. Quit Razer Synapse fully (tray icon → **Quit**).
3. Click **Finish** with "Launch" ticked.

## Checklist

| # | Try this | Expected |
|---|---|---|
| 1 | Start CS2, alt-tab out and back a few times | The profile follows; the log shows one "live slot" line per switch and no "mouse dpi" lines |
| 2 | Check the log after a game switch | No DPI or polling line, just the slot switch |
| 3 | **Mouse → Performance**: change DPI | Takes effect right away (this path still sends it) |
| 4 | Open Task Manager, watch LiteSynapse while playing | 0% CPU except at the moment of a switch |
| 5 | Open the window, close it, look at the memory column | It drops back after closing |
| 6 | **Settings → Performance → Check now** | Still finds the services, the task and the autostart |
| 7 | Everything from version 1.1.5 | Unchanged |

**Don't test Snap Tap or macros in Valve matchmaking or FACEIT.**

## If something goes wrong

**Settings → Open config folder** opens `%LOCALAPPDATA%\Programs\LiteSynapse\data`. Send me `log.txt`.

---

# LiteSynapse 1.1.5: what to try

Version 1.1.5 is the bug-test build: two full review rounds over the whole app (CS2 and anti-cheat, latency,
Windows, the mouse protocol, threading, the window), each finding checked a second time before it was fixed.
Nothing here changes how you use LiteSynapse; it fixes things that could have bitten you.

## What changed

**CS2 and anti-cheat**
- Competitive-safe now recognizes a game by its program (`cs2.exe`, VALORANT, Apex, ...), not only by the
  profile name. Renaming "CS2", linking `cs2.exe` to another profile, or not linking it at all no longer
  turns the protection off.
- Deadlock, League of Legends and GTA count as anti-cheat games now (VAC, Vanguard, BattlEye).
- A macro that is still running stops the moment you switch profiles, alt-tab into a protected game or exit
  LiteSynapse, and it releases the keys it was holding, so nothing is left pressed.
- A mouse button set to middle click no longer stays stuck down when the profile changes while you hold it.

**Windows**
- Double-clicking the LiteSynapse shortcut while it runs in the tray opens the window. It used to do nothing.
- Starting LiteSynapse while an administrator copy is running no longer crashes silently.
- Windows updates, Setup and sign-out now close LiteSynapse properly: no leftover process, no ghost tray icon.
- Run as administrator keeps its tray icon after Explorer restarts.
- The clean-up steps start Windows PowerShell by its full path.

**Mouse**
- Slots 1 and 2 are LiteSynapse's in both modes; your own profiles go to slots 3, 4 and 5. Before, the window
  let you write slot 2 and then moved the mouse off it.
- Alt-tabbing in and out of a game no longer rewrites the lighting each time.
- Writing a slot the mouse is running now updates DPI and lighting right away.
- If Razer Synapse is running and answers on the same mouse, LiteSynapse no longer mistakes its answer for its own.
- DPI and polling changed in the classic window now take the same path as the new window.
- The self-test pauses LiteSynapse's own mouse writes while it runs and puts your profile back afterwards.
- The classic window no longer reads the mouse and keyboard, or the whole log, on every profile switch.

## Install

1. Run `LiteSynapse-Setup-1.1.5.exe`. It closes the running LiteSynapse, replaces the old build and keeps your
   profiles, games and macros. No uninstall needed.
   - SmartScreen says "Windows protected your PC" because the app isn't code-signed: **More info → Run anyway**.
2. Quit Razer Synapse fully (tray icon → **Quit**) so it can't fight over the mouse and keyboard.
3. Click **Finish** with "Launch" ticked.

## Checklist

| # | Try this | Expected |
|---|---|---|
| 1 | Open LiteSynapse, then double-click the desktop shortcut | The window comes to the front (before: nothing happened) |
| 2 | **Mouse → Onboard memory** | Slots 1 and 2 show as LiteSynapse's; only 3, 4 and 5 can be written |
| 3 | **Mouse → Customize**: remap a side button, try it in Notepad | The button sends the new key about a second later |
| 4 | **Mouse → Lighting**: pick a zone and a color | Only that zone changes |
| 5 | **Settings → Gaming**: turn Competitive-safe on, start CS2 | The log says "competitive-safe: cs2.exe is anti-cheat protected" and no Snap Tap or macros run |
| 6 | Rename your CS2 profile, start CS2 again | Still protected (this is the main fix) |
| 7 | Start a game, alt-tab out and back a few times | The mouse switches once each way; the log shows no repeated lighting writes |
| 8 | **Settings → Performance**: Check now, then **Turn off Razer services** | Lists what it will turn off, asks for administrator permission once, and reports what is off |
| 9 | **Settings → Maintenance → Run self-test** | It runs, and afterwards the mouse is back on your profile |
| 10 | Sidebar → **Exit** | Window and tray icon go away; the mouse is back on slot 3 (green) |

**Don't test Snap Tap or macros in Valve matchmaking or FACEIT.** Valve kicks for Snap Tap-style input and one-key
multi-action binds on its official servers. Use a practice or offline server.

## If something goes wrong

**Settings → Open config folder** opens `%LOCALAPPDATA%\Programs\LiteSynapse\data`. Send me `log.txt` from there.

---

# LiteSynapse 1.1.4: what to try

New in version 1.1.4: **lighting per zone**. **Mouse → Lighting** has a **Zone** row: All, Scroll wheel, Logo, Side panel.

- Pick a zone, then an effect, color and brightness: only that zone changes. A green dot marks zones with their
  own lighting, and **Same as the rest** puts a zone back in line with the others.
- **All** sets every zone the same (zones with their own lighting follow it again).
- Each zone is saved with the profile and written into the mouse's live slot, like everything else.
- The lighting is no longer marked Experimental: you confirmed colors change on the mouse.

| # | Try this | Expected |
|---|---|---|
| 1 | Zone **Logo** → red | Only the logo turns red |
| 2 | Zone **Scroll wheel** → Breathing, blue | Only the wheel breathes blue |
| 3 | Zone **All** → green | Every zone is green again |
| 4 | Switch to another profile and back | Each profile keeps its own zone colors |

Everything from version 1.1.3 below still applies.

---

# LiteSynapse 1.1.3: what to try

Version 1.1.3 fixes what your 1.1.1 and 1.1.2 logs showed:

- **Your own slots stay untouched.** Version 1.1.2 kept running from slot 3 when it held the same profile, and color
  clicks were saved into it. Now LiteSynapse always runs from its own slots 1 and 2 and puts the mouse back on
  your slot when you exit.
- **Warns when Razer Synapse is running.** Synapse can change the lights and switch slots behind LiteSynapse's
  back. If it's running, a yellow banner says so on Overview, Mouse and Keyboard. Quit it from its tray icon.
- **Classic window switches instead of stacking.** Opening the classic window closes the new one, and the tray's
  "LiteSynapse" switches back.
- Quieter log: no "0F/84 failed" lines from Detect zones, Razer checks logged only when something changed.

Everything from version 1.1.2 below still applies.

## Install

1. Run `LiteSynapse-Setup-1.1.4.exe`. It closes the running LiteSynapse, replaces the old build and keeps your
   profiles, games and macros. No uninstall needed.
   - SmartScreen says "Windows protected your PC" because the app isn't code-signed: **More info → Run anyway**.
2. Quit Razer Synapse fully (tray icon → **Quit**) so it can't fight over the mouse and keyboard.
3. Click **Finish** with "Launch" ticked.

## What changed in version 1.1.2

- **Buttons are what they are, and you remap them.** No button calibration anymore: the Calibration tab is gone
  and **Mouse → Buttons** is now **Customize**, like Synapse.
  - A button you haven't remapped shows its factory default: side buttons 1–12 send 1–9, 0, -, = and the wheel
    click is middle click. These now really get written to the mouse, so **Reset to default** works on the mouse.
    Before, a slot could keep another profile's key on an unmapped button.
  - The wheel tilts and the two buttons behind the wheel have no known factory code yet. If you leave one of
    them unmapped, it keeps whatever the mouse had. Your profiles all map them, so this rarely matters.
- **Exit button** at the bottom of the sidebar, like Synapse's Exit. Closing the window leaves LiteSynapse running
  in the tray. **Exit** closes it completely, and the mouse goes back to its own onboard slot (3, green).
- **Lighting pages** say what to check if the lights don't change: Razer Synapse or Windows Dynamic Lighting can
  take over the lights (Synapse warns about the same thing).
- **New logo** (your round "RzR optimizer" badge, background removed) on the tray icon, the taskbar, the
  installer and the sidebar. The tray uses a simplified version because the text is too small to read at that size.

## From version 1.1.1 (still applies)

- The mouse runs the profile LiteSynapse shows. On the desktop that's your starting profile; in a linked game,
  the game's profile; after you click a profile, that one. Remaps, DPI, polling and lighting apply right away.
- A profile you click turns auto-switch off. Its keyboard macros and Snap Tap then work everywhere, except
  inside the LiteSynapse window.
- Keyboard lighting is Off, Static or Breathing, the only effects the BlackWidow Lite has.

## Checklist

| # | Try this | Expected |
|---|---|---|
| 1 | Look at the tray icon and the taskbar | The new round logo |
| 2 | Open LiteSynapse | Overview shows your starting profile running on the mouse ("… is running on the mouse (slot 1 or 2)") |
| 3 | **Mouse → Customize**: click a key name, pick a key | The label turns green. About a second later the button sends the new key (try it in Notepad) |
| 4 | **Mouse → Customize**, side view: pick side button 8, then **Reset to default** | It shows 8, and in Notepad the button types 8 |
| 5 | **Mouse → Performance**: change DPI and polling rate | The mouse speed changes right away |
| 6 | **Mouse → Lighting**: pick a static color | Tell me which zones change: scroll wheel, logo, side panel |
| 7 | **Keyboard → Lighting**: Off, Static, Breathing and the brightness slider | The backlight follows |
| 8 | Click a keyboard profile in the profile switcher, open Notepad, press an arrow key that has a macro | The macro runs (in Notepad, not in the LiteSynapse window) |
| 9 | Turn auto-switch back on, start CS2 | Within about a second the mouse switches to your CS2 profile |
| 10 | Alt-tab out of CS2 and back quickly (under 3 s) | The mouse doesn't switch back and forth |
| 11 | Sidebar → **Exit** → Exit | The window and tray icon go away and the mouse is back on slot 3 (green) |

**Don't test Snap Tap or macros in Valve matchmaking or FACEIT.** Valve kicks for Snap Tap-style input and one-key
multi-action binds on its official servers. Use a practice or offline server.

## If something goes wrong

**Settings → Open config folder** opens `%LOCALAPPDATA%\Programs\LiteSynapse\data`. Send me `log.txt` from there.
It shows each write to the mouse ("live slot …", "mouse lighting …", "mouse now: dpi …", "exit requested …").
