/* MostaqlK Admin playfile — state registry.
  
   Contract (design playfile mode): index.html reads window.PF_STATES[page].states
   to build each card's state chips; every chip is a real URL (?state=<id>).
   Each screen resolves ?state=empty|loading|production onto its own previewMode
   inside assets/admin-core.js — the app's genuine per-route empty/loading
   surfaces, so the generic kit surfaces are intentionally not used here. */
window.PF_STATES = {
  overview: {
    states: {
      empty:   { label: 'Empty' },
      loading: { label: 'Loading' }
    }
  },
  lifecycle: {
    states: {
      empty:   { label: 'Empty' },
      loading: { label: 'Loading' }
    }
  },
  economics: {
    states: {
      empty:   { label: 'Empty' },
      loading: { label: 'Loading' }
    }
  },
  skills: {
    states: {
      empty:   { label: 'Empty' },
      loading: { label: 'Loading' }
    }
  },
  clients: {
    states: {
      empty:   { label: 'Empty' },
      loading: { label: 'Loading' }
    }
  },
  freelancers: {
    states: {
      empty:   { label: 'Empty' },
      loading: { label: 'Loading' }
    }
  },
  timing: {
    states: {
      empty:   { label: 'Empty' },
      loading: { label: 'Loading' }
    }
  },
  content: {
    states: {
      empty:   { label: 'Empty' },
      loading: { label: 'Loading' }
    }
  },
  scoring: {
    states: {
      empty:   { label: 'Empty' },
      loading: { label: 'Loading' }
    }
  },
  parity: {
    states: {
      empty:   { label: 'Empty' },
      loading: { label: 'Loading' }
    }
  },
  telemetry: {
    states: {
      empty:   { label: 'Empty' },
      loading: { label: 'Loading' }
    }
  },
  settings: {
    states: {
      empty:   { label: 'Empty' },
      loading: { label: 'Loading' }
    }
  },
  abuse: {
    states: {
      empty:   { label: 'Empty' },
      loading: { label: 'Loading' }
    }
  }
};
