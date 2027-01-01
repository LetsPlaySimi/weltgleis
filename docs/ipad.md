# On an iPad

The game can be built for the iPad and driven with fingers alone. C# on iOS is experimental in Godot 4.8
([documentation](https://docs.godotengine.org/en/4.8/tutorials/export/exporting_for_ios.html)). So far nobody has tried this on a
real iPad.

It needs an iPad with an A12 chip or newer (iPad 8, Air 3, mini 5, Pro 2018) and iPadOS 16.

## Building

Godot exports C# for iOS only on macOS with Xcode, so the workflow
[iPad](../.github/workflows/ios.yml) does it on a runner of GitHub. These cost nothing for public repositories
([GitHub](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)).

1. On GitHub: Actions, iPad, "Run workflow". It also runs in pull requests that change the workflow, the export presets or this
   page.
   The first build takes about one hour, because Godot compresses all textures. GitHub keeps the textures for later builds, and
   deletes them if no build uses them for 7 days.
2. Open the finished run. Below "Artifacts" there are, for people who are signed in:
   - `weltgleis-ipad-unsigned`: the app as an `.ipa` file, without a signature.
   - `weltgleis-ipad-xcode-project`: the project, to build and sign it in Xcode.

On a Mac: `godot --headless --path game --import`, `mkdir -p build/ios`, then
`godot --headless --path game --export-release iPad`, and open `build/ios/Weltgleis.xcodeproj`.

## Signing

An iPad only starts apps that are signed with an Apple Account. The repository contains no account, team or key, and none belongs
into it.

| Way | Cost | What it means |
|-----|------|---------------|
| Free Apple Account | none | The app runs for 7 days, then it is signed again. At most 3 such apps on an iPad ([Apple](https://developer.apple.com/support/compare-memberships/)). |
| Apple Developer Program | 99 USD a year ([Apple](https://developer.apple.com/support/enrollment/)) | No such limits, and TestFlight can be used. |
| TestFlight | needs the program | Up to 100 people of the own team and 10,000 others install it from Apple's app. For the others Apple looks at the first build ([Apple](https://developer.apple.com/testflight/)). |

With a free account, there are two ways:

- With a Mac: open the Xcode project, choose your team and a bundle identifier of your own under "Signing & Capabilities", press Run.
- Without one: a program that signs the `.ipa` and copies it, for example [iloader](https://github.com/nab138/iloader) (Linux,
  Windows, macOS) or [Sideloadly](https://sideloadly.io/) (Windows, macOS). They are not from Apple and ask for the Apple Account;
  an account of its own for this is a good idea.

The iPad also asks for the developer mode: Settings, Privacy & Security.

## Driving with fingers

- **Outside:** one finger turns the view, two change the distance.
- **In the cab:** take a lever, switch or button with a finger and move it. A finger beside them looks around, two look closer.
  Several fingers work at once, for example power and a look at the signal.
- **Buttons at the top:** values, help, map, camera, desk and menu.
- **Desk:** everything needed for driving on the screen, for vehicles without a cab and for the view from outside.
- **Your train:** a tap adds a vehicle; the buttons above the train move, turn and remove the chosen one.

The editor needs a mouse and a keyboard and is not offered.

On an iPad all this is on by itself. To try it on a computer, `--touch` after `--` makes the mouse a finger. The menus and
the desk grow with the window, so no size has to be given. `--touch-test DIRECTORY` drives by itself with made-up fingers, from
the menu to a stop and back. It writes pictures, prints what worked, and ends with the number of failures. It needs one route,
and downloads a vehicle.

    godot --path game --resolution 1960x1362 --rendering-method mobile -- --touch --graphics low --touch-test /tmp/pictures

## How it works, and where it is rough

- There is no compiler on an iPad. Everything is compiled before (NativeAOT), so nothing may depend on reflection. The core, `geo/`
  and `api/` treat such code as an error. A new kind of JSON file needs a line in `CoreJson` or `GeoJson`.
- The workflow starts the app in the simulator of iPadOS, to see that the compiled C# runs there and gets to the main menu. It gets
  no further, because the simulator on these runners has no working OpenGL, the only way in which Godot draws there. On a Mac it
  should: `xcrun simctl launch --console-pty booted org.weltgleis.weltgleis --rendering-method gl_compatibility`.
- Memory: on a Linux computer with the graphics level "Low", which an iPad starts with, the drive above took about 1.3 GB and
  550 MB for graphics. iPadOS ends apps that take too much; how much is allowed depends on the iPad. Long trains and a higher level
  need more.
- Textures: an iPad uses the format ASTC, and a computer does not. If the ground, the ballast and the masts are magenta, the textures
  of a stack have different formats. See "All textures of a stack" in [models.md](models.md).
- Vehicles and routes are stored in the folder of the app and can be reached with the app "Files".
- Known problems in Godot that may show up: crashes with the renderer for Metal
  ([125817](https://github.com/godotengine/godot/issues/125817)) and its use of memory
  ([126738](https://github.com/godotengine/godot/issues/126738)).
