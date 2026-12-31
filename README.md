# Stack Attack

A 20-second physics cup stacking game made in Unity 6. Build 3-2-1 pyramids as many times as you can before the buzzer.

![Stack Attack](Media/cover.png)

**[Play on itch.io](https://alphaespada.itch.io/stack-attack)** · Made for the 20 Seconds Game Jam 2026

## Controls

- **Mouse:** drag cups
- **A / S:** rotate the held cup
- **P / Esc:** pause · **Space:** play again

## Scoring

- Bottom cups 33, middle cups 100, top cup 300 (599 per pyramid)
- A finished pyramid blows away and banks its points; cups standing at the buzzer also count
- Speed bonus up to +200 per cup for quick, clean first drops

## How the code works

| Script | Job |
| --- | --- |
| `Cup` | Reports its own state: held, upright, settled |
| `Draggable` | Moves cups by velocity, so they still collide while held |
| `PyramidManager` | Re-checks the pyramid every physics step, scores it, fires events |
| `GameManager` | Round state machine (Title, Countdown, Playing, Buzzer, Results), banking, HUD, saved best score |
| `CupSpawner` / `KillZone` | Refills the tray / removes fallen cups |
| `Feedback` | Listens to events for sound, screen shake and wind streaks |

Scripts talk through state checks and C# events, so lower-level scripts never depend on higher-level ones.

## Run it

Open the project in Unity 6000.6.4f1 or newer, then open `Assets/Scenes/Game.unity` and press Play.

## Credits

- [Red Cup](https://opengameart.org/content/red-cup) by plaggy (CC0)
- [Table](https://opengameart.org/content/table-to-do-the-only-thing-worth-it-in-life) by CigSmoker311 (CC0)
- Code and sound effects made with help from Claude (AI)
