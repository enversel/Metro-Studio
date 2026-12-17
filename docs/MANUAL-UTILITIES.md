# Connecting an independent shaft core

Build as usual in step 4. No intersection or intake point is selected, and
Metro Studio does not build, split, or edit any utility line or road. The
independent shaft core used by multi-platform/multi-exit layouts receives
two native sockets: one for low-voltage power and one for both water and
sewage. The vanilla probe and legacy one-platform/one-exit layout are not
changed. Older stations built without sockets are not retrofitted.

1. In a copy of the city, build an independent station with four exits.
   Choose an off-road core to distinguish manual supply from native
   roadside service.
2. With the game's electricity tool, snap a low-voltage ground cable
   between a supplied network and the core's power socket. Use the combined
   water and sewage tool to make the second connection to the wet socket.
3. Run the simulation and check the **core**, not an exit. Confirm that
   actual electricity, fresh water, and sewage values meet demand, and
   separately check four-exit access and underground transfers.
4. Save and reload the copy to confirm the two networks still supply the core.

The game may use explicit sockets instead of ordinary roadside supply.
Keep a copy of the city and be prepared to connect the new sockets even if
building near a road. A road-access warning by itself does not measure flow.
An existing core with a manually snapped pipe is enrolled in the native
water graph when needed. Only an uninitialized consumer edge is seeded
with the actual demand; the mod does not manufacture supply or set any
fulfilled values.

Logs: `[manual utilities]` for socket creation and `[exit intake]` for
live sockets. `[direct intake]` and `[direct supply]` are retained diagnostic
labels for registration and flow (not automatic construction).
