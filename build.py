"""Builds typewriter.html, a single self-contained page, from src/."""
import base64, json, pathlib

root = pathlib.Path(__file__).parent
def face(family, file, weight=400, style="normal"):
    data = base64.b64encode((root / "src/fonts" / file).read_bytes()).decode()
    return f'@font-face {{ font-family: "{family}"; font-weight: {weight}; font-style: {style}; src: url(data:font/woff2;base64,{data}) format("woff2"); }}'

faces = [face("Typewriter Worn", "worn.woff2")] + [
    face("Courier Prime", f"courier-prime-latin-{weight}-{style}.woff2", weight, style) for weight in (400, 700) for style in ("normal", "italic")]
page = (root / "src/typewriter.html").read_text(encoding="utf-8").replace("@@FONTS@@", "\n".join(faces))
sounds = {file.stem: base64.b64encode(file.read_bytes()).decode() for file in sorted((root / "src/sounds").glob("*.wav"))}
page = page.replace("@@SOUNDS@@", json.dumps(sounds))
(root / "typewriter.html").write_text(page, encoding="utf-8", newline="\n")
