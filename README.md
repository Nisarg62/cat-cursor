# Cat Cursor

Your mouse pointer, replaced by a little cat that runs after your mouse. Or a fox. Or a bunny.

![Characters running and talking](docs/demo.gif)

**[Download for Mac](https://github.com/brocketdesign/cat-cursor/releases/latest/download/Cat-Cursor.zip)** · macOS 14 or later, Apple Silicon and Intel

**[Download for Windows](https://github.com/Nisarg62/cat-cursor/releases/latest/download/Cat-Cursor-Windows.zip)** · Windows 10 or 11 (portable unsigned build)

[Watch the video](https://github.com/brocketdesign/cat-cursor/releases/latest/download/cat-cursor-square.mp4)

## Install on a Mac

1. Download and open the zip, then drag **Cat Cursor** to your Applications folder.
2. Open it. macOS blocks it the first time, because the app isn't registered with Apple (that needs a paid developer account).
3. Go to **System Settings > Privacy & Security**, scroll down and click **Open Anyway**. You only do this once.

## Install on Windows

1. Download the zip, right-click it and choose **Extract All**.
2. Open **Cat Cursor.exe**. Windows shows a blue warning, because the app isn't signed (that needs a paid certificate). Click **More info > Run anyway**.

There is nothing else to install. The cat's icon sits next to the clock, and Control-Alt-Shift-C turns it on or off. To remove the app, quit it from that icon and delete the file.

On Windows, **Hide in full-screen and borderless games** hides the cat while the focused window fills a monitor. Desktop apps (Discord, WhatsApp, Steam UI, Explorer, Terminal) and browsers keep the cat visible; fullscreen browser videos (like YouTube) gently fade it out while idle and bring it back when you move the mouse. It also pauses while **Snipping Tool** is the active window.

Your Windows settings and custom styles are stored in `%APPDATA%\Cat Cursor\` (`settings.json` and `styles.json`).

### What's New in This Windows Fork

- **More characters & coats on Windows:** **Corgi**, **Jenday & Green-cheeked conures**, **6 pet rodents**, **Lihua** brown tabby, **Simba** + **Long fur** slider, **Hedgehog**, **Godzilla**, **Darth Vader**, all **6 superheroes** with powers, and the **Tortoiseshell and white** (`tortie`) cat coat pattern.
- **Spotify reactions:** Reacts to Spotify desktop playback via Core Audio peak metering (no audio recording). After ~15 s idle, the pet dances with volume-scaled head bobs, sways, paw lifts, and floating music notes. Toggle with **`Shift + Caps Lock`** or **Cursor → Dance to Spotify music**.
- **Typing animation & visibility:** Optional **Sit and tap paws while I type** alongside **Step aside while I type**. When active, the pet hops to a nearby corner (non-repeating), sits and taps its paws at your chosen **Typing visibility** opacity, and smoothly returns when you move the mouse.
- **Richer idle animations & bedtime:** 10 new moves for four-legged pets (`groom`, `knead`, `yawn`, `wave`, `ask`, `coy`, `sniff`, `scratch`, `earShake`, `loafRest`), 4 rotating nap poses, and a stitched blue **quilt + nightcap** after 5 minutes of idle sleep.
- **Cursor tuning sliders:** **Follow speed** (50–300%), **Extra distance** (0–100), **Typing visibility** (0–100%), **per-sound-effect toggles**, voice selector/preview, and **Size** picker in the tray menu.
- **Themed tray menu & polish:** Yarn/Parts rounded menu with scrollable Style list, DWM VSync animations, no submenu flicker, native display refresh rate (`DwmFlush`), hardware-plane dot cursor, GitHub **auto-update / update check** (`Updater.cs`), and optional `UIAccess` install scripts (`windows/Install-UIAccess.ps1`).

## Turning it off

The app asks for no permissions and never goes online. On a Mac, to turn the cat off, press Control-Option-Command-C or use its menu bar icon. Quitting brings your normal arrow back.

## What it does

![Every reaction](docs/reactions.png)

Clicks, scrolling, purring and dizzy falls have soft sound effects, and each animal has its own voice. Turn them on or off in the app's icon menu, or set the volume in the **Cursor** tab.

It also has a ball of yarn you can throw around the screen (in the same menu).

## Toys

![Batting yarn, stalking a wind-up mouse, swatting a feather, hugging a plush fish](docs/toys.png)

Leave the mouse alone for a few seconds and your cat starts to play. Pick its toy in the **Cursor** tab: a ball of yarn, a wind-up mouse, a feather, a plush fish, a surprise, or nothing. A hamster or rat gets a running wheel and walnuts instead.

## 13 characters

Meet Lihua (狸花), a brown tabby with tapered forehead stripes and a dark tail tip, alongside the 12 characters shown below. Choose **Lihua stripes** under **Pattern** to try the markings in your own colours.

![The built-in characters](docs/characters.png)

## 6 pet rodents

Syrian, Djungarian, Pudding, Roborovski and Piebald Syrian hamsters, and a fancy rat. They share one model: change its body length, snout, ears, tail and pattern to make your own.

## 6 superheroes (Mac only for now)

![Voltpaw, Emberfox, Frostbun, Bouldor, Duskclaw and Novahound](docs/heroes.png)

Move fast or click to see their powers: lightning, fire, ice, earthquakes, shadow smoke and stars. They're at the end of the **Styles** row. You can also give a cape, a hero suit or a power to your own characters.

[Watch them in action](https://www.youtube.com/shorts/15-0VEQwVsY)

## Your language

![The language picker, where every language has its own meow](docs/languages.png)

English, 简体中文, Français, 日本語 and Español. The app follows your computer, and the speech bubble at the top of its window changes it.

Yours isn't there? Click the speech bubble, then **Create a language…**. You get a small text file to translate, and **Add a language…** puts it in the app right away. To share it with everyone, see [how to translate](Languages/README.md).

## Make your own

Change the colours, pattern, eyes, ears, tail and accessories, use any emoji or your own picture, or press **Surprise me**. The app's icons change to match.

The settings come in two designs, red yarn and golden cat parts. Switch between them at the top of the window.

![The settings in both designs](docs/make-your-own.png)

## Build it yourself

`./build.sh` builds the app, zips it and installs it in `~/Applications`. It needs Xcode's command line tools and nothing else.

| File | What's in it |
|---|---|
| `Pose.swift` | The moves |
| `Rig.swift` | The bones |
| `Renderer.swift` | The GPU drawing |
| `Follower.swift` | Reactions to the mouse |
| `Style.swift` | The built-in characters |
| `Powers.swift` | The superheroes' powers |
| `Toys.swift` | The toys, and how they are played with |
| `Play.swift` | The two designs of the settings, and the Mac menu |
| `Lang.swift` | Languages, with one file each in `Languages/` |

The Windows version is in `windows/` (C#, no extra packages). `dotnet build windows -c Release -p:UiAccess=false -o windows/out` makes the portable unsigned build; omitting `-p:UiAccess=false` builds with `uiAccess="true"` for local use with `windows/Install-UIAccess.ps1`. GitHub builds and tests every change.

On a Mac, your own styles are saved in `~/Library/Application Support/Cat Cursor/styles.json`. `CATCURSOR_DIR=$(mktemp -d) "build/Cat Cursor.app/Contents/MacOS/CatCursor" --logictest` runs the checks without moving your pointer. `promo/` draws the video and pictures, and `promo/sound.py` makes every sound and the music.

## Credits

- **Original project:** [brocketdesign/cat-cursor](https://github.com/brocketdesign/cat-cursor) — core macOS & Windows apps, characters, GPU shaders, sounds, and community PRs (`#4`, `#38`, `#39`, `#40`, `#48`, `#73`, `#77`, `#81`, `#84`, `#86`, `#88`, `#92`, `#97`, `#102`, `#103`, `#107`, `#108`, `#109`, `#110`, `#112`).
- **Enhancements fork:** [Newlyk/Cat-Cursor-Enhancements-and-new-features](https://github.com/Newlyk/Cat-Cursor-Enhancements-and-new-features) — Spotify reactions (`Spotify.cs`), typing paw-tapping animation, richer idle animations, rotating nap poses, bedtime quilt & nightcap, and the tortoiseshell-and-white coat pattern.
- **Original concept:** Inspired by the "Cat cursor" concept by [bitan paul (@bitan_builds)](https://x.com/bitan_builds/status/2136065279038029899). All code and drawings here were made from scratch.
