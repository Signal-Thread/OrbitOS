`ScGameActions` presses a game action for the player, such as lights or landing gear, through the game's own telemetry service. Reference: [ScGameActions](https://github.com/Signal-Thread/OrbitOS/wiki/API-Telemetry#scgameactions).

> **Only when the player presses something.** RSI's Developer Terms allow an action only as the direct result of deliberate player input: a click, a key or a physical button. Never call `TriggerAsync` from a telemetry update, an alert, a timer or a loop. No macros and no automation.

The player also has to allow it in the game: **Options > Comms, FOIP, VR & Head Tracking > Game Telemetry Actions: Yes**. It is off by default.

`channels` and `client` below come from [Telemetry](Telemetry.md#connect).

```csharp
using SignalThread.Orbit.Telemetry;

using var actions = new ScGameActions(passphrase: () => ScPassphraseLocator.Find(channels));

// To build your buttons: what the running game allows right now.
var list = await actions.ListAsync();
if (list.Outcome != ScActionOutcome.Ok) Console.WriteLine(list.Message);
foreach (var action in list.Actions) Console.WriteLine($"{action.Name}: {action.DisplayName}");

// In a button's click handler, and nowhere else.
async Task OnLightsClicked()
{
    var result = await actions.TriggerAsync("v_lights");
    if (!result.Succeeded) Console.WriteLine(result.Message);
}
```

Call `ListAsync` first. The client refuses these itself, without asking the game:

| Outcome | Why |
|---|---|
| `NotListed` | The action isn't in the last list, or you haven't asked for one |
| `RateLimited` | The same action within 200 ms, or while a hold of it is still running |
| `HoldNotAllowed` | You passed `holdMs` for an action that can't be held |

A hold lasts 10 seconds at most. The other outcomes come from the game, for example `ActionsDisabledInGame` when the option above is off, and `MapInactive` when the player isn't in the right seat. `Message` is always a sentence you can show. Treat `Unspecified` as unknown, not as done.

## Show the state on the button

```csharp
var state = ScActionMirror.For("v_lights", client.Snapshot);   // null when telemetry doesn't show it
```

This is for display only. Use it to draw the button, never to decide whether to press it.
