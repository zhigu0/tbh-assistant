#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Sync the synthesis calculator item table from the current item encyclopedia.

The assistant keeps two different item files:

  data/encyclopedia.json  the item encyclopedia data file
  data/items.json         loaded into AppData.Items; used by the synthesis
                          calculator, auto-synthesis product checks, etc.

When the website gets new items, building the encyclopedia alone does not add
them to the synthesis calculator.  This script fills that gap:

  * adds non-removed encyclopedia items that are missing from items.json
  * refreshes the canonical fields of existing item records
    (n/en/g/l/t/c/s = name/English name/grade/level/subtype/category/sprite)
  * keeps entries that only exist in items.json (legacy/local items)
  * never deletes an entry
  * does NOT modify synth.json or recognition templates

By default this is a PREVIEW only.  Use --apply to write.  The assistant loads
items.json at startup, so close/restart it after applying.  The script does not
create backups automatically; make sure you have a backup first.
"""
from __future__ import annotations

import argparse
import json
import os
import sys
import tempfile
from collections import Counter
from pathlib import Path

EXTRA_ROOTS = [
    os.environ.get("TBH_ASSISTANT_DIR", "").strip(),
    os.environ.get("TBH_WORKSPACE_DIR", "").strip(),
]

# items.json record field -> encyclopedia item field
FIELD_MAP = (
    ("n", "name", ""),
    ("en", "en", ""),
    ("g", "grade", ""),
    ("l", "level", 0),
    ("t", "subtype", ""),
    ("c", "category", ""),
    ("s", "sprite", ""),
)


def configure_stdout():
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
        sys.stderr.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass


def unique_paths(paths):
    out = []
    seen = set()
    for p in paths:
        try:
            rp = p.resolve()
        except OSError:
            continue
        key = str(rp).lower()
        if key in seen:
            continue
        seen.add(key)
        out.append(rp)
    return out


def discover_roots():
    here = Path(__file__).resolve().parent
    owner_app = here.parent if here.name.lower() == "tools" else here
    roots = [owner_app]
    for value in EXTRA_ROOTS:
        if value:
            roots.append(Path(value))
    return unique_paths([p for p in roots if p.is_dir()])


def discover_encyclopedias(roots):
    candidates = []
    for root in roots:
        for p in (root / "appdata" / "encyclopedia.json", root / "data" / "encyclopedia.json"):
            if p.is_file():
                candidates.append(p)
    return unique_paths(candidates)


def discover_item_targets(roots):
    targets = []
    for root in roots:
        for p in (root / "appdata" / "items.json", root / "data" / "items.json"):
            if p.is_file():
                targets.append(p)
    return unique_paths(targets)


def load_json(path):
    with open(path, "r", encoding="utf-8-sig") as f:
        return json.load(f)


def item_record(e):
    rec = {}
    for short, long, default in FIELD_MAP:
        v = e.get(long, default)
        if short == "l":
            try:
                v = int(v or 0)
            except (TypeError, ValueError):
                v = 0
        elif v is None:
            v = ""
        rec[short] = v
    return rec


def merge_items(encyclopedia, items_root):
    source_items = encyclopedia.get("items")
    if not isinstance(source_items, list):
        raise ValueError("encyclopedia.json has no items list")
    target_items = items_root.get("items")
    if not isinstance(target_items, dict):
        raise ValueError("items.json has no items object")

    stats = {
        "source": len(source_items),
        "added": 0,
        "updated": 0,
        "removed_new_skipped": 0,
        "source_removed": 0,
        "target_only": 0,
    }
    added_categories = Counter()
    updated_fields = Counter()
    added_samples = []
    updated_samples = []
    seen_ids = set()
    duplicates = []

    for e in source_items:
        if not isinstance(e, dict):
            continue
        iid = str(e.get("id", "")).strip()
        if not iid:
            continue
        if iid in seen_ids:
            duplicates.append(iid)
            continue
        seen_ids.add(iid)
        removed = bool(e.get("removed"))
        if removed:
            stats["source_removed"] += 1

        rec = item_record(e)
        cur = target_items.get(iid)
        if cur is None:
            if removed:
                stats["removed_new_skipped"] += 1
                continue
            target_items[iid] = rec
            stats["added"] += 1
            added_categories[rec.get("c", "")] += 1
            if len(added_samples) < 12:
                added_samples.append((iid, rec.get("n", ""), rec.get("g", ""), rec.get("c", "")))
            continue

        if not isinstance(cur, dict):
            target_items[iid] = rec
            stats["updated"] += 1
            updated_fields["*"] += 1
            if len(updated_samples) < 8:
                updated_samples.append((iid, "*"))
            continue

        changed = []
        for k, v in rec.items():
            if cur.get(k) != v:
                cur[k] = v
                changed.append(k)
        if changed:
            stats["updated"] += 1
            for k in changed:
                updated_fields[k] += 1
            if len(updated_samples) < 8:
                updated_samples.append((iid, ",".join(changed)))

    for iid in target_items:
        if str(iid) not in seen_ids:
            stats["target_only"] += 1

    stats["duplicates"] = duplicates
    stats["added_categories"] = added_categories
    stats["updated_fields"] = updated_fields
    stats["added_samples"] = added_samples
    stats["updated_samples"] = updated_samples
    stats["total_after"] = len(target_items)
    return stats


def write_atomic(path, data):
    fd, tmp_name = tempfile.mkstemp(prefix=path.name + ".", suffix=".tmp", dir=str(path.parent))
    os.close(fd)
    try:
        with open(tmp_name, "w", encoding="utf-8", newline="\n") as f:
            json.dump(data, f, ensure_ascii=False, separators=(",", ":"))
            f.write("\n")
            f.flush()
            os.fsync(f.fileno())
        os.replace(tmp_name, path)
    finally:
        try:
            if os.path.exists(tmp_name):
                os.remove(tmp_name)
        except OSError:
            pass


def fmt_counter(c):
    return ", ".join("%s:%d" % (k if k else "?", v) for k, v in sorted(c.items()))


def main(argv=None):
    configure_stdout()
    parser = argparse.ArgumentParser(
        description="把图鉴 encyclopedia.json 中的物品同步到合成计算器的 items.json。默认只预览，不写入。"
    )
    parser.add_argument("--encyclopedia", help="指定 encyclopedia.json（默认自动选择最新的一份）")
    parser.add_argument(
        "--items",
        action="append",
        default=None,
        help="指定要更新的 items.json；可重复。默认在脚本所在目录及 TBH_ASSISTANT_DIR/TBH_WORKSPACE_DIR 中查找",
    )
    parser.add_argument("--apply", action="store_true", help="真正写入；不加时只预览差异")
    args = parser.parse_args(argv)

    roots = discover_roots()
    if args.encyclopedia:
        enc_path = Path(args.encyclopedia)
        if not enc_path.is_file():
            print("找不到 encyclopedia：%s" % enc_path, file=sys.stderr)
            return 2
    else:
        candidates = discover_encyclopedias(roots)
        if not candidates:
            print("找不到 encyclopedia.json（已检查 appdata/data 目录）。请用 --encyclopedia 指定。", file=sys.stderr)
            return 2
        enc_path = max(candidates, key=lambda p: (p.stat().st_mtime_ns, str(p)))

    if args.items:
        targets = unique_paths([Path(p) for p in args.items])
        missing = [str(p) for p in targets if not p.is_file()]
        if missing:
            print("找不到 items.json：%s" % ", ".join(missing), file=sys.stderr)
            return 2
    else:
        targets = discover_item_targets(roots)
        if not targets:
            print("找不到可同步的 items.json。请用 --items 指定。", file=sys.stderr)
            return 2

    try:
        encyclopedia = load_json(enc_path)
    except Exception as ex:
        print("读取 encyclopedia 失败：%s（%s）" % (enc_path, ex), file=sys.stderr)
        return 2

    print("图鉴源：%s" % enc_path)
    print("目标：")
    for p in targets:
        print("  %s" % p)

    any_change = False
    written = 0
    failed = 0
    for target in targets:
        try:
            root = load_json(target)
            stats = merge_items(encyclopedia, root)
        except Exception as ex:
            print("  [失败] %s：%s" % (target, ex), file=sys.stderr)
            failed += 1
            continue

        changed = stats["added"] > 0 or stats["updated"] > 0
        any_change = any_change or changed
        print(
            "  目标 %s：来源 %d 条，现有/更新后 %d 条；新增 %d，字段更新 %d，标记 removed 但未新增 %d，仅目标侧 %d"
            % (
                target.name,
                stats["source"],
                stats["total_after"],
                stats["added"],
                stats["updated"],
                stats["removed_new_skipped"],
                stats["target_only"],
            )
        )
        if stats["added"]:
            print("    新增分类：%s" % fmt_counter(stats["added_categories"]))
            if stats["added_samples"]:
                print(
                    "    新增示例：%s"
                    % "；".join("%s %s [%s/%s]" % s for s in stats["added_samples"])
                )
        if stats["updated"]:
            print("    更新字段：%s" % fmt_counter(stats["updated_fields"]))
            if stats["updated_samples"]:
                print(
                    "    更新示例：%s"
                    % "；".join("%s(%s)" % s for s in stats["updated_samples"])
                )
        if stats["duplicates"]:
            print("    警告：encyclopedia 内重复 ID %s" % ",".join(stats["duplicates"][:10]))
        if stats["source_removed"]:
            print("    来源中已标记 removed 的条目：%d（不删除现有条目）" % stats["source_removed"])

        if changed and args.apply:
            try:
                write_atomic(target, root)
                written += 1
                print("    已写入")
            except Exception as ex:
                failed += 1
                print("    写入失败：%s" % ex, file=sys.stderr)
        elif changed:
            print("    预览：未写入")

    print("")
    if failed:
        print("有 %d 个目标处理失败。" % failed, file=sys.stderr)
        return 1
    if args.apply:
        if any_change:
            print("已完成：写入 %d 个文件。请重启助手，使新物品表生效。" % written)
        else:
            print("没有差异，未写入任何文件。")
    else:
        if any_change:
            print("预览完成，未写入。确认无误后运行：python tools\\sync_calculator_items.py --apply")
        else:
            print("所有目标都已与图鉴同步，没有差异。")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
