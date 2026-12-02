# Tutorial voice (ElevenLabs)

Voice lines of the hologram in the TRAINING mission (Lt. Nara Voss, flight control). Generate them in ElevenLabs,
save them as `Assets/Resources/Tutorial/tut_01.mp3` … `tut_09.mp3` (wav also works), and the game plays them
automatically and drives the hologram's mouth from their loudness. Without the files, the hologram still
"talks" from the subtitles.

## Voice Design prompt (ElevenLabs -> Voices -> Voice Design)

> A confident young woman in her late twenties, a starfighter squadron's flight controller talking to a rookie
> pilot over a military radio channel. Warm but brisk and focused, slightly husky mid-low voice, neutral
> American accent, clear diction, calm authority with a hint of a smile. Speaks at a quick, steady pace like
> mission radio chatter. Clean studio recording, no background noise.

Settings: Stability 45-55 %, Similarity 75 %, Style 20-30 %, Speaker boost on. Model: Eleven v3 (or Multilingual v2).
Optional radio feel: add a light band-pass (300-3400 Hz) in an audio editor - or leave it clean,
the game's sound already sits on top.

## Lines (one file per line)

| File | Line | Delivery | The mission does after the line |
|---|---|---|---|
| tut_01 | Rookie, this is Lieutenant Nara Voss on the command channel. I'll talk you through your first run. | warm, welcoming | - |
| tut_02 | Move your mouse to steer. Go on, swing the nose left and right. | encouraging | waits for steering |
| tut_03 | W opens the throttle, S brakes. Feel the difference. | matter-of-fact | waits for W / S |
| tut_04 | Rocks ahead! Left mouse button or Space fires your lasers. Clear me a path. | urgent, sharper | sends 6 rocks, 3 must be shot |
| tut_05 | Right mouse or F launches a torpedo. Big rock, big boom. | playful | sends one big rock |
| tut_06 | Those blue crystals charge your nitro. Hold Shift to burn it. | upbeat | sends a chain of crystals, waits for nitro |
| tut_07 | A and D roll the ship. Q fires a homing missile at the nearest target. | calm, instructive | sends 2 drones |
| tut_08 | You've got three shields. Grab the shield pickups to recharge them. Don't waste them. | serious, protective | sends a shield pickup |
| tut_09 | Gate B is marked on your HUD. Get there as fast as you can. Good luck, rookie! | proud, energetic | puts gate B ahead |

The current clips were cut from one recording (`ElevenLabs ... female pilot_ivc_s35_sim75_v4.mp3`) at its pauses.

With Eleven v3 you can steer delivery with audio tags in the text, e.g.
`[warmly] Rookie, this is Lieutenant Nara Voss…`, `[urgent] Rocks ahead!…`, `[playful] Big rock, big boom.`

The text in the game is in `Assets/Scripts/Tutorial.cs` (`Script`) - keep it identical to the recordings,
the subtitles are typed out over each clip's length.
