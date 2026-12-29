"""Formattatori italiani e CSS base condiviso per i template documento."""
import datetime as dt

def euro(x):
    if x is None: return ""
    s = f"{float(x):,.2f}"
    return s.replace(",", "X").replace(".", ",").replace("X", ".")

def eurosign(x): return euro(x) + " €"

def datait(iso):
    if not iso: return ""
    if isinstance(iso, dt.date): d = iso
    else: d = dt.date.fromisoformat(iso[:10])
    return d.strftime("%d/%m/%Y")

def meseanno(iso):
    mesi = ["","Gennaio","Febbraio","Marzo","Aprile","Maggio","Giugno","Luglio",
            "Agosto","Settembre","Ottobre","Novembre","Dicembre"]
    d = dt.date.fromisoformat(iso[:10])
    return f"{mesi[d.month]} {d.year}"

BASE_CSS = """
* { box-sizing: border-box; }
@page { size: A4; margin: 0; }
html,body { margin:0; padding:0; }
body { font-family: 'DejaVu Sans', Arial, Helvetica, sans-serif; color:#111; font-size:11px; }
.page { width:210mm; min-height:296mm; padding:14mm 15mm; background:#fff; position:relative; }
.doc-title { font-size:15px; font-weight:bold; letter-spacing:.3px; }
.small { font-size:9px; } .xs { font-size:8px; color:#444; }
.muted { color:#555; }
.row { display:flex; } .between { justify-content:space-between; }
.b { font-weight:bold; }
table { border-collapse:collapse; width:100%; }
td,th { padding:3px 6px; vertical-align:top; }
.grid td { border:1px solid #bbb; }
.k { color:#333; font-size:9px; text-transform:uppercase; letter-spacing:.2px; }
.v { font-size:11px; font-weight:bold; }
.hr { border:0; border-top:1px solid #999; margin:8px 0; }
.hdr-band { background:#0a3d62; color:#fff; padding:8px 12px; }
.hdr-band.green { background:#1e5631; } .hdr-band.grey { background:#37474f; }
.hdr-band.maroon { background:#6a1b1a; } .hdr-band.navy { background:#12395b; }
.stamp { position:absolute; opacity:.75; border:2px solid #1a5; color:#1a5; padding:4px 10px;
         font-weight:bold; transform:rotate(-8deg); border-radius:4px; font-size:12px; }
.sig { margin-top:26px; font-family:'DejaVu Serif',Georgia,serif; font-style:italic; font-size:15px; }
.box { border:1px solid #999; padding:8px 10px; }
.tot { background:#f0f3f7; font-weight:bold; }
.note { font-size:8px; color:#555; line-height:1.35; }
"""

def page(inner, css_extra=""):
    return f"""<!doctype html><html lang="it"><head><meta charset="utf-8">
<style>{BASE_CSS}{css_extra}</style></head><body><div class="page">{inner}</div></body></html>"""

def kv(k, v):
    return f'<div><div class="k">{k}</div><div class="v">{v}</div></div>'
