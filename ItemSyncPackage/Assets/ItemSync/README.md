# ItemSync

A drop-in replacement for VRCObjectSync on pickups, for worlds with many loose items. It was built for the
Campsite world, which has about 1,500 synced items.

Each live VRCObjectSync costs about 0.7 µs a frame in VRChat, even while the item lies still. ItemSync syncs nothing by
itself. Up to 16 items share one ItemChunk (Manual sync), and a chunk only sends when one of its items changes.

Needs: VRChat Worlds SDK 3 with UdonSharp 1.x.

## Setup

1. Import `ItemSync.unitypackage`. UdonSharp compiles the three scripts on import.
2. Give each item a Rigidbody, a VRCPickup and an ItemSync. Pick one of these, from Tools > ItemSync:
   - **Convert VRCObjectSync in scene** swaps every VRCObjectSync for an ItemSync.
   - **Add to selected pickups** adds an ItemSync to the selected objects.
3. Run **Rebuild chunks** every time you add, remove or duplicate synced items. The first two commands run it for
   you. It makes the root `ItemChunks` object (the chunks plus one ItemRide) and links every item to its chunk.

Items inside an object pool or a switched-off parent work too: their state waits in the chunk until they come on.

## How it moves

| When the item is | What happens |
|---|---|
| Held | The holder sends once: which hand, and the item's pose in that hand bone. Every other client puts it on that bone every frame (ItemRide), so it tracks remote hands smoothly. Nothing more is sent while it is held. |
| Dropped or thrown | The player driving it runs the physics and sends pose and velocity 5 times a second until it rests, or for 8 seconds. The others glide along the predicted path, then lay it down at the resting pose. |
| At rest | Nothing is sent. A late joiner gets the last state of every item from the chunks. |

The driver is `who`, a synced player id, not VRChat object ownership. Before anyone touches an item, the master drives
it, as with VRCObjectSync. When a player leaves, the items they drove go back to the master.

## Using it from your own item scripts

Put your script on the same object as the ItemSync. The calls match VRCObjectSync's where they overlap:

```csharp
ItemSync sync = (ItemSync)GetComponent(typeof(ItemSync));

sync.Mine();                 // instead of Networking.IsOwner(gameObject)
sync.TakeOwn();              // instead of Networking.SetOwner(...)
sync.Holder();               // the player holding it, here or elsewhere, or null
sync.SetKinematic(true);     // same as VRCObjectSync
sync.SetGravity(false);
sync.FlagDiscontinuity();
sync.TeleportTo(spot);
sync.Carry(true);            // you move it by script (a cart's bed, a box): poses go out until Carry(false)
sync.Follow();               // keep sending its pose while it moves (at least 8 more seconds)
```

Small per-item state rides along for free in `sync.s0` and `sync.s1` (ints) and `sync.f0` (a float), for things like
lit/unlit or how full a bucket is. To use them:

- **Sending:** set them on the client that drives the item, then call `sync.Send()`.
- **Receiving:** other clients get `_ItemNet()` on every script in the item's `notify` list. Read `s0`, `s1` and `f0`
  there. **Rebuild chunks** fills `notify` with each script that has a public `_ItemNet` method.
- **Driver changes:** `_ItemOwner()` is called when the driving player changes.
- **Starting values:** these fields start at 0. If your script needs other starting values, add an editor-only
  `public void ItemSyncInitState(ItemSync s)` that sets them. Rebuild chunks calls it.

```csharp
public bool lit;
ItemSync sync;
void Start() { sync = (ItemSync)GetComponent(typeof(ItemSync)); }
public override void OnPickupUseDown() { lit = !lit; sync.s0 = lit ? 1 : 0; sync.Send(); Show(); }
public void _ItemNet() { lit = sync.s0 != 0; Show(); }
```

## Limits

- 16 items per chunk. A chunk sends every slot whenever any one slot changes. Each slot has a sequence number, so an
  older copy can never undo a newer change.
- `s0`, `s1` and `f0` are all the per-item state there is. An item with more state should keep its own Manual-sync
  behaviour for it.
- A synced behaviour on the item itself (Continuous or Manual) brings back the per-object cost. Use sync mode None on
  the item's own scripts where you can.
