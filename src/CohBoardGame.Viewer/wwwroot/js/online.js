// Games over the internet: the player's id, kept in a cookie for this site (the relay is elsewhere, so the id is sent
// in a header, never as a cookie), and copying the invite link.
window.cohOnline = {
  player: (fresh) => {
    const found = document.cookie.split("; ").find((c) => c.startsWith("coh-player="));
    if (found) return decodeURIComponent(found.substring("coh-player=".length));
    document.cookie = `coh-player=${encodeURIComponent(fresh)}; max-age=315360000; path=/; SameSite=Lax`;
    return fresh;
  },
  copy: async (text) => {
    try {
      await navigator.clipboard.writeText(text);
      return true;
    } catch {
      return false;
    }
  },
};
