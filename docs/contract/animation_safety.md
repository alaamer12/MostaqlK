# Animation Safety

- **Description:** Guarantees no unhandled timer or animation exception
  terminates native desktop dispatchers, no looping transform floods off-thread
  native finalizers, and reduced-motion preferences pause ambient animations.
  Excludes polling cadence schedules and visual layout styling.
- **Ownership:** OoU — Layer 3 (App Hosts) exclusively owns frame timers,
  compositor transforms, reduced-motion checks, and native handle disposal.
- **Reason:** Dispatcher callbacks and GPU composition handles exist only in
  native presentation hosts; unhandled delegate faults bypass managed crash
  handlers and fail fast natively. Price paid: host animations require
  defensive wrappers and static pause states rather than unconstrained loops.
