"""Re-render the design-canvas boards in this folder to PNG, without the canvas.

    python render_boards.py                 # every *.dc.html -> ../images-rerender/<Name>.png
    python render_boards.py PosterPrint     # one board

Needs Python Playwright with Chromium (pip install playwright; playwright install chromium).
The boards are static HTML wrapped in the canvas's <x-dc> element; this strips the
wrapper and the canvas runtime script, then screenshots each board at its own size.
"""
import pathlib, re, sys
from playwright.sync_api import sync_playwright

HERE = pathlib.Path(__file__).resolve().parent
OUT = HERE.parent / "images-rerender"

def plain(html: str) -> str:
    html = re.sub(r'<script[^>]*support\.js[^>]*></script>', '', html)
    html = re.sub(r'<script type="text/x-dc".*?</script>', '', html, flags=re.S)
    return (html.replace('<x-dc>', '<div>').replace('</x-dc>', '</div>')
                .replace('<helmet>', '').replace('</helmet>', ''))

def main(names):
    OUT.mkdir(exist_ok=True)
    files = [HERE / f"{n}.dc.html" for n in names] if names else sorted(HERE.glob("*.dc.html"))
    with sync_playwright() as p:
        browser = p.chromium.launch()
        for f in files:
            html = plain(f.read_text(encoding="utf-8"))
            m = re.search(r'width: (\d+)px; height: (\d+)px', html)
            w, h = (int(m.group(1)), int(m.group(2))) if m else (1440, 900)
            tmp = OUT / (f.stem.replace('.dc', '') + ".html")
            tmp.write_text(html, encoding="utf-8")
            page = browser.new_page(viewport={"width": w, "height": h}, device_scale_factor=1)
            page.goto(tmp.as_uri()); page.wait_for_timeout(300)
            png = OUT / (f.name.replace('.dc.html', '') + ".png")
            page.screenshot(path=str(png)); page.close(); tmp.unlink()
            print(png.name)
        browser.close()

if __name__ == "__main__":
    main(sys.argv[1:])
