# Test harness

Runs the real game with the mod on its own copy of the game folder, out of sight, and gives back a log and pictures.

A scenario file says what to do: load a map, take a gun, fire, open the shop, take a picture. A run takes 10 to 30 seconds.

## What keeps the real game safe

- The game runs from a copy. No links lead back to the Steam folder.
- In the copy the company name is changed (`BuggyCode` to `BHSandbox`, same length), so Unity's save folder, log and registry key are other ones than yours. On top of that the plugin sends the save folder and all PlayerPrefs to `<sandbox>/data`, which is emptied before every run.
- `steam_api64.dll` is taken out of the copy. The game then goes its own "Steam is not available" way: no achievements, no stats, no lobby, no voice. The game has no licence check, and nothing of that kind is changed.
- `BHTestGuard.dll` runs before the game does and ends the process unless everything above is in place. The plugin checks again once the game is up.
- The game window is on a separate Windows desktop. It cannot be seen, cannot come to the front and gets nothing from the keyboard and mouse. Sound is off.
- Before and after every run the runner compares the real save folder (hashes and times), the game's registry keys and the listing of the live game folder. Any difference is an error (exit code 2).
- It does not start while a "Birds Hunting" is running, and stops its own copy if you start one. It only ever ends the process it started.

## Setting up, once

Git Bash, from the folder of this file. `BOX` is any empty folder with 2 GB free that is not inside Steam.

```bash
G="C:/Program Files (x86)/Steam/steamapps/common/Birds Hunting"
BOX=/c/bh-sandbox
mkdir -p $BOX
bash build.sh $BOX "$G"
$BOX/bhtest.exe setup
```

`setup` copies the game to `$BOX/game` (1 GB) and the mod that is installed now to `$BOX/mod-live`. That mod is tested when nothing else is named. The path of the live game is at the top of `Runner.cs`.

For hunts with two players make a second sandbox next to it, with the same name and a 2 at the end: `mkdir -p ${BOX}2/mod-live; bash build.sh ${BOX}2 "$G"; ${BOX}2/bhtest.exe setup`.

After a game update: delete `game` and run `setup` again. After a change to the harness: only `bash build.sh $BOX`.

## Running

```bash
W() { cygpath -w "$1"; }
bash ../build.sh "$G" /c/bh-sandbox/new.dll                                  # build the mod

$BOX/bhtest.exe run "$(W scenarios/guns-0.4.txt)"                             # the mod in mod-live
$BOX/bhtest.exe run "$(W scenarios/guns-0.4.txt)" --dll "$(W $BOX/new.dll)"   # its models, another DLL
$BOX/bhtest.exe run "$(W my.txt)" --dll "$(W $BOX/new.dll)" --add "$(W /c/models/rpg7)"   # with a new model folder
$BOX/bhtest.exe run "$(W my.txt)" --mod "$(W /c/out/BirdsHuntingRifles)"      # a whole plugin folder

$BOX/bhtest.exe compare <run folder> <run folder>       # how much each picture differs
$BOX/bhtest.exe sheet <run folder> <out.png> "*_hip" 3  # many pictures on one, 3 in a row
```

| Option | |
|---|---|
| `--out folder` | where the results go (otherwise `<sandbox>/runs/<time>-<scenario>`): a new folder, an empty one or an earlier run's, which is replaced |
| `--mod folder` | plugin folder to test (otherwise `mod-live`) |
| `--dll file` | puts this DLL in place of the one in the plugin folder |
| `--add folder` | puts this folder, a model for example, into the plugin folder under its own name; may be given several times |
| `--config file` | a `.cfg` for the mod; without it the mod starts with its own defaults |
| `--limit seconds` | ends the game after this time (120) |
| `--size 1280x720` | size of the pictures |
| `--friend file` | starts a second copy, in the second sandbox, that plays this scenario: see "Two players". Its results are in the folder `friend` |
| `--friend-mod folder` | another plugin folder for the second copy; `none`: it has the game without the mod |
| `--mode batch` | no window at all. Faster, but pictures stay black |

Exit codes: 0 all good, 1 something in the run failed, 2 something of the owner's changed, 3 not run.

Only one run at a time; a second one waits for the first.

## Results

`summary.txt` (read this first), `report.json` (every step with its note, errors, warnings, exceptions, frame times, memory), `bepinex.log`, `player.log`, `guard.txt`, `owner.txt` and the pictures.

A run is not "ok" when a step fails, or when anything logs an error or an exception. A failed step does not stop the rest.

## Scenario files

One command per line. `#` starts a comment. Names with spaces go in quotes.

Time runs in fixed steps of 1/60 s, so a second of game time takes less than a second and runs are alike. `pace real` switches to real time.

| Command | |
|---|---|
| `scene SampleScene` | loads a map and waits until it plays: `SampleScene`, `Marsh`, `QuailField`, `RabbitHill`, `Training` |
| `menu` | back to the main menu |
| `wait 1.5`, `frames 3` | game time, frames |
| `pace step`, `pace real` | fixed steps or real time |
| `seed 1` | random numbers from here on |
| `day 0.5` | holds the sun: 0 first light, 0.5 midday, 1 dark |
| `money 20000` | sets the money |
| `ammo 4 200` | adds ammo to a pouch: 0 red shells, 4 rifle, 5 pistol, and the mod's newer kinds |
| `give 13 1` | puts gun 13 on key 1 |
| `equip 13 1` | the same, and takes it in hand |
| `aim on`, `aim off` | |
| `fire 3`, `hold 1.5` | single shots, trigger held for 1.5 s |
| `reload` | and waits until it is done |
| `key G`, `key E 0.5` | taps or holds a key |
| `down W`, `up W`, `wheel 1` | |
| `stand x y z [yaw]` | |
| `at "Rifle rounds" 1.9 [yaw]` | stands 1.9 m in front of a thing and looks at it |
| `look yaw pitch`, `lookat "Name"`, `lookat x y z` | pitch below 0 is up |
| `shop [gun]`, `buy 8 3`, `customize`, `close` | gun shop page, buy gun 8 for key 3, the mod's Customize menu |
| `birds off`, `birds on`, `birds clear` | the game's own birds |
| `birds 6 Mallard 25 9` | six birds crossing, 25 m away, 9 m up |
| `shoot clays 8 0.7 0.5 aim on` | shoots at 8 flying clays (map Training) or `birds` like a player and says how many were hit: leads by 0.7 of what is right, hand off by 0.5 degrees. Also `hold 2.5` (full auto), `many 12` (in the air at once), `speed 170` (of a rocket, m/s), `far 32`, `kind Mallard`. The giant eagle kills the hunter after some minutes: `set EagleBoss.Instance.nextVisit 99999` keeps it away |
| `track 0.5 700` | keeps the nearest bird in the sights for 0.5 s, leading it for a 700 m/s bullet |
| `pic name` | the screen with the HUD and menus |
| `pic name view` | first person without HUD |
| `pic name free x,y,z x,y,z [fov]` | camera at a place, looking at a place |
| `pic name around "Thing" [turn] [tilt] [distance]` | a thing where it stands |
| `pic name studio held [turn] [tilt] [distance]` | a thing alone on grey |
| `figure Bob 13 Aim 5 front:11 90 Finish=gold empty` | the game's figure of another hunter with this gun: `Low`, `Ready`, `Aim`, `Run` or `Reload`, pitch, place, direction; then parts (`-` for none) and `empty` if wanted. Again with the same name: changes him |
| `find "Name"` | where things with this name are; fails when there is none |
| `get what`, `set what value` | `rounds`, `capacity`, `reserve`, `gun`, `gunname`, `money`, `hunted`, `birds`, `pos`, `pouch:4`, `owns:13`, or any `Class.member.member` |
| `expect what == value` | also `!=`, `<`, `>`, `<=`, `>=`; fails when it is not so |
| `call Class.Method values...` | any static method, private ones too, or a method of the first such component on the map; the answer is the step's note. Values: numbers, `true`, text, `x,y,z` or `me`, `front:10` and so on for a place, an object's name |
| `perf name 5` | frame times for 5 s in real time without a frame limit |
| `allow text` | errors with this text do not count |
| `bake folder` | has the game turn the PNG pictures in this folder and the ones below into `.bc`. Only folders next to the sandbox |
| `log text`, `end` | |

### Two players

`bhtest.exe run host.txt --friend guest.txt` starts two copies, a second `--friend` a third one (in a sandbox with a 3 at the end). `--friend-mod` belongs to the `--friend` before it; `none` there, or `--mod none`, is a player without the mod. They meet through this PC's own address 127.0.0.1; the harness refuses every other one, and the runner reports any other connection. Only the way in is not the game's: no Steam, no lobby.

| Command | |
|---|---|
| `host SampleScene ff` | opens a hunt on this map; `ff`: with friendly fire |
| `join Name` | waits for the other copy's hunt and joins it; without a name as Friend |
| `pace real` | both copies need it from here on, or their clocks run apart |
| `say word`, `hear word 60` | one copy waits until the other has said the word |
| `friend wait`, `friend look`, `friend near 20`, `friend state` | waits for the other hunter, looks at him, stands 20 m from him, tells how he is |
| `friend holds 13 Finish=gold,!loaded` | within 3 s exactly this gun is seen in his hands, with these parts; under 8: one of the game's own. `loaded` only for guns whose round can be seen |
| `friend carries Piece`, `friend carries nothing` | puts a box in his hands the way the game does with a piece of the eagle |
| `friend is Name` | with three players: who is meant from here on |
| `parts 13 Finish=gold,Stock=plum` | as if chosen in the customize menu |
| `feed 30 30 3` | host: for 30 s three birds at a time cross 30 m in front of the friend, or until somebody says `enough` |
| `shoot flock 4 1 0.5 far 40` | like `shoot birds`, at the birds that are there |
| `numbers` | writes what every new gun can do to `numbers.txt`, to compare runs |

Names: `"Name"`, `Na*me`, `Parent/Name`, `Name#2` for the second one, `held` for the gun in hand, `friend` for the other hunter.

Places: `x,y,z`, `me`, `front:10` (10 m ahead, on the ground), `air:10` (10 m ahead of the eye), `of:Name`.

## What it cannot show

- Online play as it really is: Steam, lobbies, voice, slow or broken connections, more than three players.
- Sound. It is off, and nobody listens.
- How it feels: recoil, mouse speed, whether aiming is comfortable.
- True frame rates of a hunt. `perf` compares two builds on the same PC; it is not what a player gets in full screen.
- Animated things pixel for pixel. Clouds, grass and smoke differ from run to run, so `compare` always reports small differences outdoors. Run the same build twice to see how much is normal.
- The mod's installer. Files are copied straight in.
