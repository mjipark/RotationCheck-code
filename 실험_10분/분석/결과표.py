"""10분 실험(P01, P02)의 보고서 표 1 값과 그림 3(FMS)을 다시 만든다.

실행 (저장소 맨 위 폴더에서):
    python3 실험_10분/분석/결과표.py

필요: Python 3, matplotlib (그림만). 결과: 표 값은 화면에, 그림은 실험_10분/그림/pilot_fms_재생성.png
P03은 기록 파일이 없어 100회전당 FMS(선형 3.5, 스프링 3.3)만 보고서에 있다.
"""
import csv, os, re, statistics as st

ROOT = os.path.join(os.path.dirname(__file__), "..", "데이터")
SESSIONS = {
    ("P01", "선형"): "P01/P01_Linear_20261202_190416",
    ("P01", "스프링"): "P01/P01_Spring_20261203_175607",
    ("P02", "선형"): "P02/P02_Linear_20261202_182856",
    ("P02", "스프링"): "P02/P02_Spring_20261203_184347",
}
SHEETS = {
    ("P01", "선형"): "P01/P01_Linear_session1_sheet.txt",
    ("P01", "스프링"): "P01/P01_Spring_session2_sheet.txt",
    ("P02", "선형"): "P02/P02_Linear_session1_sheet.txt",
    ("P02", "스프링"): "P02/P02_Spring_session2_sheet.txt",
}

def rows(path):
    return list(csv.DictReader(open(os.path.join(ROOT, path), encoding="utf-8")))

def sheet(path):
    txt = open(os.path.join(ROOT, path), encoding="utf-8").read()
    fms = [int(v) for _, v in re.findall(r"(\d+):(\d+)", txt.split("FMS by minute:")[1].split("\n")[0])]
    ts = [float(x) for x in re.findall(r"TS=([\d.]+)", txt)]   # [사전, 사후]
    return fms, ts[1] - ts[0]

fms_by = {}
print(f"{'':12s}{'100회전당FMS':>12s}{'10분회전':>9s}{'FMS최대':>8s}{'SSQ변화':>8s}{'명중률':>7s}"
      f"{'표적시간':>8s}{'회전후명중':>9s}{'시작벽':>8s}{'오차°':>6s}")
for key, base in SESSIONS.items():
    R, T = rows(base + "_rotations.csv"), rows(base + "_targets.csv")
    P = [p for p in rows(base + "_probes.csv") if p.get("practice", "0") == "0" and p["result"] == "answered"]
    fms, dssq = sheet(SHEETS[key]); fms_by[key] = fms
    turns = sum(float(r["t"]) <= 600 for r in R)
    last = {r["target"]: float(r["t"]) for r in R if r["target"] != "-1"}
    hits = [x for x in T if x["result"] == "hit"]
    t2h = st.median(float(x["endT"]) - last[x["target"]] for x in hits if x["target"] in last)
    print(f"{key[0]} {key[1]:6s}{fms[9] / turns * 100:12.1f}{turns:9d}{max(fms):8d}{dssq:+8.1f}"
          f"{len(hits) / len(T):7.0%}{st.median(float(x['timeSec']) for x in T):8.2f}{t2h:9.2f}"
          f"{sum(int(p['wallCorrect']) for p in P):4d}/{len(P):<3d}{st.mean(float(p['absErrorDeg']) for p in P):6.0f}")

try:
    import matplotlib; matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    fig, axs = plt.subplots(1, 2, figsize=(6, 2.6), sharey=True)
    for ax, pid in zip(axs, ("P01", "P02")):
        for cond, c, name in (("선형", "#2f6db3", "Linear"), ("스프링", "#d9622b", "Spring")):
            ax.plot(range(1, 11), fms_by[(pid, cond)], c=c, marker="o", label=name)
        ax.set_title(pid); ax.set_xlabel("minute"); ax.set_ylim(0, 20)
    axs[0].set_ylabel("FMS"); axs[1].legend(frameon=False)
    out = os.path.join(os.path.dirname(__file__), "..", "그림", "pilot_fms_재생성.png")
    fig.tight_layout(); fig.savefig(out, dpi=150); print("그림:", os.path.normpath(out))
except ImportError:
    print("matplotlib이 없어 그림은 건너뜀")
