/* v4-saved — persisted bookmark store shared by the project-details page
   (save toggle) and the v4-saved list page. Entries are "source:projectId"
   strings in localStorage under 'mostaqlk-saved', so saves survive across
   platforms and sessions in the prototype. */
(function () {
  if (window.V4Saved) return;

  var KEY = 'mostaqlk-saved';

  function ls(k) { try { return localStorage.getItem(k); } catch (e) { return null; } }
  function lsSet(k, v) { try { localStorage.setItem(k, v); } catch (e) {} }

  function ids() {
    try {
      var a = JSON.parse(ls(KEY));
      return Array.isArray(a) ? a : [];
    } catch (e) { return []; }
  }

  function has(src, id) { return ids().indexOf(src + ':' + id) !== -1; }

  /* Returns the NEW saved state (true = now saved). */
  function toggle(src, id) {
    var key = src + ':' + id;
    var list = ids();
    var i = list.indexOf(key);
    var nowSaved;
    if (i === -1) { list.push(key); nowSaved = true; }
    else { list.splice(i, 1); nowSaved = false; }
    lsSet(KEY, JSON.stringify(list));
    return nowSaved;
  }

  function remove(src, id) {
    var key = src + ':' + id;
    var list = ids().filter(function (k) { return k !== key; });
    lsSet(KEY, JSON.stringify(list));
  }

  window.V4Saved = { key: KEY, ids: ids, has: has, toggle: toggle, remove: remove };
})();
