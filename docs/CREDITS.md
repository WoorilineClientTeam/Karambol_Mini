# Credits

## Sound effects

All recorded sounds are by **Kenney** ([kenney.nl](https://www.kenney.nl)), released under
[CC0 1.0](http://creativecommons.org/publicdomain/zero/1.0/) (public domain; credit is not required).
The licence text ships next to the files: `Assets/Karambol/Audio/Kenney License.txt`.

| Used for | Files (`Assets/Karambol/Audio/`) | Kenney pack |
|---|---|---|
| Coin hitting coin | `impactGeneric_light_000`–`004` | [Impact Sounds](https://kenney.nl/assets/impact-sounds) |
| Coin hitting a cushion | `impactWood_medium_000`–`004` | Impact Sounds |
| Coin dropping into a pocket | `impactSoft_medium_000`–`004` | Impact Sounds |
| Flicking the striker | `impactWood_light_000`–`004` | Impact Sounds |
| Menu and button taps | `select_001` | [Interface Sounds](https://kenney.nl/assets/interface-sounds) |
| Turn timer warning (played twice) | `tick_002` | Interface Sounds |
| Board won / lost | `jingles_PIZZI02` / `jingles_PIZZI01` | [Music Jingles](https://kenney.nl/assets/music-jingles) |

Wiring: `GameAudio` (on the Game scene) holds the clips. A slot left empty falls back to a sound
built in code by `SfxSynth`.
