"""Tiny one-off receiver: serves a page that accepts Blobs via postMessage and POSTs them back here.
Saves to ../dl/<name>.zip. Names restricted to [A-Za-z0-9_]."""
import http.server, os, re, sys
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'dl')
PAGE = b"""<!doctype html><title>recv</title><pre id=l>ready</pre><script>
window.addEventListener('message', async e => {
  if (e.origin !== 'https://sketchfab.com') return;
  const {name, blob} = e.data;
  const r = await fetch('/up?name=' + encodeURIComponent(name), {method: 'POST', body: blob});
  document.getElementById('l').textContent += '\\n' + name + ' ' + r.status;
  e.source.postMessage({name, status: r.status}, 'https://sketchfab.com');
});
</script>"""
class H(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        self.send_response(200); self.send_header('Content-Type', 'text/html'); self.end_headers(); self.wfile.write(PAGE)
    def do_POST(self):
        m = re.match(r'^/up\?name=([A-Za-z0-9_]+)$', self.path)
        if not m: self.send_response(400); self.end_headers(); return
        n = int(self.headers['Content-Length']); data = self.rfile.read(n)
        os.makedirs(OUT, exist_ok=True)
        open(os.path.join(OUT, m.group(1) + '.zip'), 'wb').write(data)
        print('saved', m.group(1), n, flush=True)
        self.send_response(200); self.end_headers()
http.server.ThreadingHTTPServer(('0.0.0.0', int(sys.argv[1]) if len(sys.argv) > 1 else 8765), H).serve_forever()
