#!/usr/bin/env python3
"""Generate the static SVG figures used in the documentation.

Why a generator instead of hand-drawn images:
  * every number is written once, next to the artifact it came from;
  * the output is plain SVG, so it renders on GitHub, in MkDocs and in print
    without JavaScript;
  * a reviewer can diff the data block instead of eyeballing a bitmap.

Run from the repository root:  python docs/assets/generate_charts.py

Sources (all in this checkout unless noted):
  * SENTiVENT company-level AUC + cluster CI:
    backend/StockTimeMachine.RealBenchmark report.json and
    docs/narrative-similarity-benchmark.md (main repository).
  * BBM ablation deltas: the same report.json, section bbmAblations.
  * Clustering ARI at 0.75: CLUSTERING_EVALUATION.md (main repository).
  * Threshold stability ranges: the same CLUSTERING_EVALUATION.md.
"""
from pathlib import Path

OUT = Path(__file__).resolve().parent / "charts"
OUT.mkdir(parents=True, exist_ok=True)

INK = "#1f2430"
MUTED = "#5b6472"
RULE = "#d8dde5"
ACCENT = "#4338ca"
ACCENT_2 = "#c2410c"
POS = "#166534"
NEG = "#991b1b"


def esc(text: str) -> str:
    return (text.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;"))


def svg_open(width: int, height: int, title: str, desc: str) -> list[str]:
    return [
        f'<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" '
        f'viewBox="0 0 {width} {height}" role="img" aria-labelledby="t d">',
        f'<title id="t">{esc(title)}</title>',
        f'<desc id="d">{esc(desc)}</desc>',
        f'<rect width="{width}" height="{height}" fill="#ffffff"/>',
    ]


def text(x, y, s, size=12, fill=INK, anchor="start", weight="normal"):
    return (
        f'<text x="{x}" y="{y}" font-family="Segoe UI, Helvetica, Arial, sans-serif" '
        f'font-size="{size}" fill="{fill}" text-anchor="{anchor}" font-weight="{weight}">{esc(s)}</text>'
    )


def forest_plot(filename, title, rows, xmin, xmax, ref=None, xlabel="", width=820):
    """rows: (label, value, low, high, note)."""
    row_h = 30
    top = 64
    left = 250
    right = width - 120
    height = top + row_h * len(rows) + 50

    def sx(v):
        return left + (v - xmin) / (xmax - xmin) * (right - left)

    parts = svg_open(width, height, title, xlabel)
    parts.append(text(left, 26, title, size=15, weight="600"))
    parts.append(text(left, 44, xlabel, size=11, fill=MUTED))

    # grid
    ticks = 5
    for i in range(ticks + 1):
        v = xmin + (xmax - xmin) * i / ticks
        x = sx(v)
        parts.append(f'<line x1="{x:.1f}" y1="{top - 8}" x2="{x:.1f}" y2="{height - 38}" stroke="{RULE}" stroke-width="1"/>')
        parts.append(text(x, height - 22, f"{v:.2f}", size=10, fill=MUTED, anchor="middle"))

    if ref is not None:
        x = sx(ref)
        parts.append(f'<line x1="{x:.1f}" y1="{top - 8}" x2="{x:.1f}" y2="{height - 38}" stroke="{MUTED}" stroke-width="1.2" stroke-dasharray="4 3"/>')
        parts.append(text(x + 4, top - 12, f"reference {ref:g}", size=10, fill=MUTED))

    for i, (label, value, low, high, note) in enumerate(rows):
        y = top + i * row_h + 12
        parts.append(text(left - 12, y + 4, label, size=11.5, anchor="end"))
        x1, x2, xm = sx(low), sx(high), sx(value)
        colour = POS if (ref is not None and low > ref) else (NEG if (ref is not None and high < ref) else ACCENT)
        parts.append(f'<line x1="{x1:.1f}" y1="{y}" x2="{x2:.1f}" y2="{y}" stroke="{colour}" stroke-width="2"/>')
        for x in (x1, x2):
            parts.append(f'<line x1="{x:.1f}" y1="{y - 5}" x2="{x:.1f}" y2="{y + 5}" stroke="{colour}" stroke-width="2"/>')
        parts.append(f'<circle cx="{xm:.1f}" cy="{y}" r="5" fill="{colour}"/>')
        if note:
            parts.append(text(right + 10, y + 4, note, size=10.5, fill=MUTED))
    parts.append("</svg>")
    (OUT / filename).write_text("\n".join(parts), encoding="utf-8")


def bar_chart(filename, title, rows, ymin, ymax, ref=None, ylabel="", width=820):
    """rows: (label, value)."""
    top, bottom, left, right = 64, 46, 270, width - 40
    row_h = 28
    height = top + row_h * len(rows) + bottom

    def sx(v):
        return left + (v - ymin) / (ymax - ymin) * (right - left)

    parts = svg_open(width, height, title, ylabel)
    parts.append(text(left, 26, title, size=15, weight="600"))
    parts.append(text(left, 44, ylabel, size=11, fill=MUTED))
    for i in range(6):
        v = ymin + (ymax - ymin) * i / 5
        x = sx(v)
        parts.append(f'<line x1="{x:.1f}" y1="{top - 6}" x2="{x:.1f}" y2="{height - bottom + 6}" stroke="{RULE}"/>')
        parts.append(text(x, height - 18, f"{v:.2f}", size=10, fill=MUTED, anchor="middle"))
    if ref is not None:
        x = sx(ref)
        parts.append(f'<line x1="{x:.1f}" y1="{top - 6}" x2="{x:.1f}" y2="{height - bottom + 6}" stroke="{MUTED}" stroke-dasharray="4 3"/>')
    for i, (label, value) in enumerate(rows):
        y = top + i * row_h + 10
        parts.append(text(left - 12, y + 5, label, size=11.5, anchor="end"))
        x0, x1 = sx(min(0, value) if ymin < 0 else ymin), sx(value)
        parts.append(f'<rect x="{min(x0, x1):.1f}" y="{y - 8}" width="{abs(x1 - x0):.1f}" height="16" rx="2" fill="{ACCENT}"/>')
        parts.append(text(max(x0, x1) + 6, y + 5, f"{value:.3f}", size=10.5, fill=MUTED))
    parts.append("</svg>")
    (OUT / filename).write_text("\n".join(parts), encoding="utf-8")


def interval_plot(filename, title, rows, xmin, xmax, ref, xlabel, width=820):
    """rows: (label, low, high, note)."""
    row_h = 30
    top, left, right = 64, 250, width - 130
    height = top + row_h * len(rows) + 50

    def sx(v):
        return left + (v - xmin) / (xmax - xmin) * (right - left)

    parts = svg_open(width, height, title, xlabel)
    parts.append(text(left, 26, title, size=15, weight="600"))
    parts.append(text(left, 44, xlabel, size=11, fill=MUTED))
    for i in range(6):
        v = xmin + (xmax - xmin) * i / 5
        x = sx(v)
        parts.append(f'<line x1="{x:.1f}" y1="{top - 8}" x2="{x:.1f}" y2="{height - 38}" stroke="{RULE}"/>')
        parts.append(text(x, height - 22, f"{v:.2f}", size=10, fill=MUTED, anchor="middle"))
    x = sx(ref)
    parts.append(f'<line x1="{x:.1f}" y1="{top - 8}" x2="{x:.1f}" y2="{height - 38}" stroke="{ACCENT_2}" stroke-width="1.4" stroke-dasharray="5 3"/>')
    parts.append(text(x + 4, top - 12, f"production {ref:g}", size=10, fill=ACCENT_2))
    for i, (label, low, high, note) in enumerate(rows):
        y = top + i * row_h + 12
        parts.append(text(left - 12, y + 4, label, size=11.5, anchor="end"))
        if low is None:
            parts.append(text(sx(ref), y + 4, "no perfect range", size=10.5, fill=MUTED))
            continue
        x1, x2 = sx(low), sx(high)
        parts.append(f'<line x1="{x1:.1f}" y1="{y}" x2="{x2:.1f}" y2="{y}" stroke="{ACCENT}" stroke-width="7" stroke-linecap="round" opacity="0.75"/>')
        parts.append(text(right + 10, y + 4, note, size=10.5, fill=MUTED))
    parts.append("</svg>")
    (OUT / filename).write_text("\n".join(parts), encoding="utf-8")


# --------------------------------------------------------------------------
# 1. SENTiVENT company-level AUC with company-cluster 95% bootstrap CI.
#    Values verified against the report.json snapshot and the published table.
# --------------------------------------------------------------------------
sentivent = [
    ("Unbalanced OT", 0.632, 0.519, 0.737),
    ("MMD-cosine", 0.642, 0.533, 0.741),
    ("Mean pooling", 0.662, 0.559, 0.757),
    ("Weighted Jaccard", 0.670, 0.558, 0.762),
    ("BBM (production)", 0.725, 0.621, 0.821),
    ("Chamfer", 0.725, 0.621, 0.821),
    ("Sinkhorn", 0.735, 0.621, 0.829),
    ("Partial OT", 0.735, 0.621, 0.829),
    ("Hybrid refinement", 0.735, 0.630, 0.832),
]
forest_plot(
    "sentivent_auc_ci.svg",
    "SENTiVENT company-level AUC with 95% company-cluster bootstrap CI",
    [(l, v, lo, hi, f"{v:.3f}") for l, v, lo, hi in sentivent],
    0.45, 0.90, ref=0.5,
    xlabel="AUC (n = 435 company pairs, 102 positives, effective n = 30 companies). Chance = 0.5.",
)

# --------------------------------------------------------------------------
# 2. BBM ablations: AUC difference vs the production BBM baseline, with CI.
#    None is significant (every interval crosses zero).
# --------------------------------------------------------------------------
ablations = [
    ("Medoid", -0.0376, -0.1058, 0.0393),
    ("Article-level", -0.0060, -0.0665, 0.0621),
    ("Arithmetic mean", 0.0000, -0.0008, 0.0010),
    ("Floor 0.30", 0.0000, 0.0000, 0.0000),
    ("Floor 0.50", 0.0000, 0.0000, 0.0000),
    ("Min-directed", 0.0079, -0.0109, 0.0270),
    ("Hybrid refinement", 0.0084, -0.0783, 0.0954),
    ("One-to-one", 0.0092, -0.0696, 0.0970),
    ("Equal weight", 0.0093, -0.0476, 0.0654),
    ("Sqrt weight", 0.0131, -0.0096, 0.0369),
]
forest_plot(
    "bbm_ablation_ci.svg",
    "BBM ablations: AUC difference vs production BBM (95% CI)",
    [(l, v, lo, hi, f"{v:+.3f}") for l, v, lo, hi in ablations],
    -0.13, 0.13, ref=0.0,
    xlabel="Delta AUC. No variant is significant: every interval includes zero. n = 435 pairs, 30 clusters.",
)

# --------------------------------------------------------------------------
# 3. Clustering: ARI against declared truth at the production 0.75 cut.
# --------------------------------------------------------------------------
ari = [
    ("A - one narrative", 0.000),
    ("B - rho 0.65", 1.000),
    ("B - rho 0.75", 1.000),
    ("B - rho 0.80", 1.000),
    ("B - rho 0.85", 0.554),
    ("B - vol 3", 1.000),
    ("B - vol 30", 1.000),
    ("B - bridge", 1.000),
    ("C - mixed", 0.776),
]
bar_chart(
    "clustering_ari.svg",
    "Average-linkage clustering at 0.75: adjusted Rand index by fixture",
    ari, 0.0, 1.05, ref=None,
    ylabel="ARI against declared fixture truth. A is degenerate (one true cluster), so its 0.000 is not a quality score.",
)

# --------------------------------------------------------------------------
# 4. Threshold ranges where ARI = 1, per fixture. Disjoint ranges are the
#    evidence that one global threshold cannot be optimal everywhere.
# --------------------------------------------------------------------------
ranges = [
    ("A - one narrative", None, None, "none"),
    ("B - rho 0.65", 0.59, 0.85, "wide"),
    ("B - rho 0.75", 0.68, 0.85, "wide"),
    ("B - rho 0.80", 0.72, 0.85, "wide"),
    ("B - rho 0.85", 0.77, 0.85, "disjoint from C"),
    ("C - mixed", 0.59, 0.62, "disjoint from B-0.85"),
]
interval_plot(
    "clustering_threshold_ranges.svg",
    "Threshold ranges where ARI = 1 (synthetic fixtures)",
    ranges, 0.55, 0.90, 0.75,
    xlabel="Cosine threshold. Production 0.75 sits inside the B band but outside C's perfect band.",
)

print("wrote:")
for p in sorted(OUT.glob("*.svg")):
    print(f"  {p.relative_to(Path.cwd())}  ({p.stat().st_size} bytes)")
