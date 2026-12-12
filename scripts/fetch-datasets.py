"""Download the public corpora used by the real narrative benchmark.

Everything lands under artifacts/benchmark/raw (gitignored). No dataset is
redistributed with the repository: SENTiVENT is CC-BY-4.0, while SentiFM and
EDT declare no license and are used locally for research only.

Usage: python scripts/fetch-datasets.py [--root DIR]
"""
import argparse
import hashlib
import io
import os
import tarfile
import urllib.request

SENTIVENT = "https://huggingface.co/datasets/GillesJacobs/sentivent/resolve/main"
EDT = "https://huggingface.co/datasets/agungpambudi/corporate-event-detection/resolve/main"
SENTIFM_GUID = "g6k89"
SENTIFM_SHA256 = "ad68afb2d353c2d9af8bbaca8526289b8f3d6c06914f572320e97f206712727a"


def download(url, path):
    if os.path.exists(path) and os.path.getsize(path) > 0:
        print(f"keep   {path}")
        return
    os.makedirs(os.path.dirname(path), exist_ok=True)
    print(f"fetch  {url}")
    with urllib.request.urlopen(url, timeout=120) as response:
        data = response.read()
    with open(path, "wb") as handle:
        handle.write(data)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", default=".")
    args = parser.parse_args()
    raw = os.path.join(args.root, "artifacts", "benchmark", "raw")

    for split in ("train", "validation", "test"):
        download(f"{SENTIVENT}/data/sentivent_unified_document/{split}.jsonl",
                 os.path.join(raw, "sentivent_unified_document", f"{split}.jsonl"))
    download(f"{SENTIVENT}/README.md", os.path.join(raw, "SENTiVENT_README.md"))
    download(f"{SENTIVENT}/metadata/corpus_statistics.json",
             os.path.join(raw, "SENTiVENT_corpus_statistics.json"))

    for split in ("train", "dev"):
        download(f"{EDT}/datasets/event-detection/{split}.txt",
                 os.path.join(raw, "edt_event_detection", f"{split}.txt"))
    download(f"{EDT}/README.md", os.path.join(raw, "EDT_README.md"))

    archive = os.path.join(raw, "sentifm", "bratannotationfiles.tar.gz")
    download(f"https://osf.io/download/{SENTIFM_GUID}/", archive)
    digest = hashlib.sha256(open(archive, "rb").read()).hexdigest()
    if digest != SENTIFM_SHA256:
        raise SystemExit(f"SentiFM archive hash mismatch: {digest}")
    target = os.path.join(raw, "sentifm")
    with tarfile.open(archive) as tar:
        tar.extractall(target, filter="data")
    print(f"extract {target}")


if __name__ == "__main__":
    main()
