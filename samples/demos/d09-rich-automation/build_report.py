import html
import json
import os
from pathlib import Path

payload = json.loads(os.environ.get("RPA_INPUT_JSON", "{}"))
output_dir = Path(payload.get("OutputDir", "demo-output/d09-rich-automation"))
if not output_dir.is_absolute():
    repo_root = Path(__file__).resolve().parents[3]
    output_dir = (repo_root / output_dir).resolve()
output_dir.mkdir(parents=True, exist_ok=True)

shots = payload.get("MonitorShots") or []
labels = [
    "01 · Search result page",
    "02 · Browser full screen",
    "03 · Notepad window",
    "04 · Screen monitor #1",
    "05 · Screen monitor #2",
    "06 · Screen monitor #3",
]
cards = []
for index, shot in enumerate(shots):
    path = Path(str(shot))
    label = labels[index] if index < len(labels) else f"Screen evidence #{index + 1}"
    cards.append(
        '<article class="card">'
        f'<h2>{html.escape(label)}</h2>'
        f'<a href="{html.escape(path.name)}" target="_blank">'
        f'<img src="{html.escape(path.name)}" alt="{html.escape(label)}" />'
        '</a>'
        f'<p>{html.escape(str(path))}</p>'
        '</article>'
    )

search_text = str(payload.get("SearchPageText", ""))
notepad_text = str(payload.get("NotepadText", ""))
page = f"""<!DOCTYPE html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8" />
  <title>D09 Rich Automation Report</title>
  <style>
    * {{ box-sizing: border-box; }}
    body {{ margin: 0; font-family: "Segoe UI", sans-serif; background: #0f172a; color: #172033; }}
    header {{ padding: 42px 6vw; color: white; background: linear-gradient(125deg, #312e81, #0369a1); }}
    header h1 {{ margin: 0 0 10px; font-size: 32px; }}
    main {{ max-width: 1440px; margin: auto; padding: 28px; }}
    .summary {{ display: grid; grid-template-columns: repeat(auto-fit, minmax(190px, 1fr)); gap: 14px; }}
    .metric, .card, details {{ background: white; border-radius: 14px; padding: 18px; box-shadow: 0 10px 28px #00000024; }}
    .metric small {{ display: block; opacity: .65; margin-bottom: 7px; }}
    .metric strong {{ font-size: 20px; }}
    .grid {{ display: grid; grid-template-columns: repeat(auto-fit, minmax(420px, 1fr)); gap: 20px; margin-top: 24px; }}
    .card img {{ width: 100%; max-height: 480px; object-fit: contain; background: #e2e8f0; border-radius: 8px; }}
    .card p {{ font-size: 11px; word-break: break-all; opacity: .65; }}
    details {{ margin-top: 22px; }}
    pre {{ white-space: pre-wrap; word-break: break-word; max-height: 320px; overflow: auto; }}
  </style>
</head>
<body>
  <header><h1>D09 Rich Automation</h1><div>Google / fallback search · Notepad · Full-screen monitoring</div></header>
  <main>
    <section class="summary">
      <div class="metric"><small>Browser mode</small><strong>{html.escape(str(payload.get('BrowserMode', '')))}</strong></div>
      <div class="metric"><small>Search query</small><strong>{html.escape(str(payload.get('SearchQuery', '')))}</strong></div>
      <div class="metric"><small>Monitor iterations</small><strong>{html.escape(str(payload.get('MonitorCount', 0)))}</strong></div>
      <div class="metric"><small>Screen size</small><strong>{html.escape(str(payload.get('ScreenWidth', '')))} × {html.escape(str(payload.get('ScreenHeight', '')))}</strong></div>
      <div class="metric"><small>Image evidence</small><strong>{len(shots)}</strong></div>
    </section>
    <section class="grid">{''.join(cards)}</section>
    <details><summary>Notepad content</summary><pre>{html.escape(notepad_text)}</pre></details>
    <details><summary>Search page text</summary><pre>{html.escape(search_text[:8000])}</pre></details>
  </main>
</body>
</html>
"""

report_path = output_dir / "rich-automation-report.html"
report_path.write_text(page, encoding="utf-8")
print(json.dumps({
    "reportPath": str(report_path),
    "imageCount": len(shots),
    "outputDir": str(output_dir)
}, ensure_ascii=False))
