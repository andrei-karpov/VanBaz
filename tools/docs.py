"""Build and preview the public VanBaz documentation."""

from __future__ import annotations

import argparse
import functools
import json
import os
from pathlib import Path
import random
import shutil
import subprocess
import sys
import tomllib
from html.parser import HTMLParser
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import unquote, urljoin, urlsplit

ROOT = Path(__file__).resolve().parents[1]
CONFIG = tomllib.loads((ROOT / "zensical.toml").read_text(encoding="utf-8"))["project"]
SITE = (ROOT / CONFIG["site_dir"]).resolve()
SITE_URL = CONFIG["site_url"]
BASE_PATH = urlsplit(SITE_URL).path


class Links(HTMLParser):
    def __init__(self) -> None:
        super().__init__(convert_charrefs=True)
        self.ids: set[str] = set()
        self.links: list[str] = []

    def handle_starttag(self, tag: str, attributes: list[tuple[str, str | None]]) -> None:
        attrs = dict(attributes)
        if attrs.get("id"):
            self.ids.add(attrs["id"])
        for attribute in ("href", "src"):
            if attrs.get(attribute):
                self.links.append(attrs[attribute])


def check_links() -> None:
    pages: dict[Path, Links] = {}
    for path in SITE.rglob("*.html"):
        content = path.read_text(encoding="utf-8")
        parser = Links()
        parser.feed(content)
        pages[path.resolve()] = parser
    errors = []
    for path, page in pages.items():
        page_url = urljoin(SITE_URL, path.relative_to(SITE).as_posix())
        for link in page.links:
            url = urlsplit(urljoin(page_url, link))
            if url.scheme not in ("http", "https") or url.netloc != urlsplit(SITE_URL).netloc:
                continue
            if not url.path.startswith(BASE_PATH):
                errors.append(f"{path.relative_to(SITE)}: outside site prefix: {link}")
                continue
            target = (SITE / unquote(url.path[len(BASE_PATH):])).resolve()
            if target.is_dir():
                target /= "index.html"
            if not target.is_relative_to(SITE) or not target.is_file():
                errors.append(f"{path.relative_to(SITE)}: missing target: {link}")
            elif url.fragment and target in pages and unquote(url.fragment) not in pages[target].ids:
                errors.append(f"{path.relative_to(SITE)}: missing anchor: {link}")
    if errors:
        raise RuntimeError("\n".join(sorted(set(errors))))
    print(f"Documentation built: {len(pages)} HTML pages; local links and images are valid.", flush=True)


def build() -> None:
    sibling = Path(sys.executable).with_name("zensical.exe" if os.name == "nt" else "zensical")
    command = str(sibling) if sibling.is_file() else shutil.which("zensical")
    if not command:
        raise RuntimeError("Install requirements-docs.txt into the current Python environment.")
    subprocess.run([command, "build", "--clean", "--strict"], cwd=ROOT, check=True)
    check_links()


class PreviewHandler(SimpleHTTPRequestHandler):
    def translate_path(self, path: str) -> str:
        parsed = urlsplit(path)
        relative = parsed.path[len(BASE_PATH):] if parsed.path.startswith(BASE_PATH) else ""
        return super().translate_path("/" + relative)

    def do_GET(self) -> None:
        path = urlsplit(self.path).path
        if path == "/":
            self.send_response(302)
            self.send_header("Location", BASE_PATH)
            self.end_headers()
            return
        if not path.startswith(BASE_PATH):
            self.send_error(404)
            return
        super().do_GET()


def preview(port: int | None, state_file: Path | None, no_build: bool) -> None:
    if not no_build:
        build()
    if not (SITE / "index.html").is_file():
        raise RuntimeError("Build the documentation first.")
    handler = functools.partial(PreviewHandler, directory=SITE)
    ports = [port] if port is not None else random.sample(range(49152, 65536), 100)
    server = None
    for candidate in ports:
        if candidate is None or not 49152 <= candidate <= 65535:
            raise ValueError("Preview port must be in the range 49152–65535.")
        try:
            server = ThreadingHTTPServer(("127.0.0.1", candidate), handler)
            break
        except OSError:
            if port is not None:
                raise
    if server is None:
        raise RuntimeError("No free preview port was found.")
    url = f"http://127.0.0.1:{server.server_port}{BASE_PATH}"
    if state_file:
        state_file.parent.mkdir(parents=True, exist_ok=True)
        state_file.write_text(json.dumps({"pid": os.getpid(), "url": url, "site": str(SITE)}), encoding="utf-8")
    print(f"Preview: {url}", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("build", help="Build with strict validation and check local links")
    serve = commands.add_parser("preview", help="Serve a local preview using the GitHub Pages prefix")
    serve.add_argument("--port", type=int)
    serve.add_argument("--state-file", type=Path)
    serve.add_argument("--no-build", action="store_true")
    args = parser.parse_args()
    if args.command == "build":
        build()
    else:
        preview(args.port, args.state_file, args.no_build)


if __name__ == "__main__":
    main()
