"""Run one HTTP interop executable against an isolated loopback server."""

import subprocess
import sys
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer


class Handler(BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path != "/bindgen":
            self.send_error(404)
            return

        body = b"Bindgen HTTP"
        self.send_response(200)
        self.send_header("Content-Type", "application/octet-stream")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)


def main():
    with ThreadingHTTPServer(("127.0.0.1", 18765), Handler) as server:
        thread = threading.Thread(target=server.serve_forever)
        thread.start()
        try:
            subprocess.run([sys.argv[1]], check=True, timeout=15)
        finally:
            server.shutdown()
            thread.join()


if __name__ == "__main__":
    main()
