#!/usr/bin/env python3
"""Validate RailOS UTF-8 JSON locale resources using only Python stdlib."""

from __future__ import annotations

import argparse
import collections
import json
import pathlib
import re
import sys
from typing import Iterable


KEY_PATTERN = re.compile(r"^[a-z][a-z0-9_]*(?:\.[a-z][a-z0-9_]*)+$")
TOKEN_PATTERN = re.compile(
    r"\{(?P<name>[A-Za-z][A-Za-z0-9_.-]*):"
    r"(?P<type>text|int|number|time|location)\}"
)


class ValidationError(Exception):
    """A locale cannot safely be consumed by the runtime loader."""


def _reject_duplicate_pairs(pairs: Iterable[tuple[str, object]]) -> dict[str, object]:
    result: dict[str, object] = {}
    for key, value in pairs:
        if key in result:
            raise ValidationError(f"duplicate key: {key}")
        result[key] = value
    return result


def read_locale(path: pathlib.Path) -> dict[str, str]:
    raw = path.read_bytes()
    if raw.startswith(b"\xef\xbb\xbf"):
        raise ValidationError(f"{path}: UTF-8 BOM is not permitted")
    try:
        text = raw.decode("utf-8", errors="strict")
    except UnicodeDecodeError as error:
        raise ValidationError(f"{path}: invalid UTF-8: {error}") from error
    try:
        value = json.loads(text, object_pairs_hook=_reject_duplicate_pairs)
    except (json.JSONDecodeError, ValidationError) as error:
        raise ValidationError(f"{path}: invalid JSON: {error}") from error
    if not isinstance(value, dict):
        raise ValidationError(f"{path}: root must be an object")
    for key, item in value.items():
        if not isinstance(key, str) or not KEY_PATTERN.fullmatch(key):
            raise ValidationError(f"{path}: unstable or invalid key: {key!r}")
        if not isinstance(item, str):
            raise ValidationError(f"{path}: {key} must contain a string")
    return value  # type: ignore[return-value]


def placeholders(text: str, source: str) -> collections.Counter[tuple[str, str]]:
    found = collections.Counter(
        (match.group("name"), match.group("type"))
        for match in TOKEN_PATTERN.finditer(text)
    )
    remainder = TOKEN_PATTERN.sub("", text).replace("{{", "").replace("}}", "")
    if "{" in remainder or "}" in remainder:
        raise ValidationError(f"{source}: malformed placeholder")
    return found


def effective_resources(
    english: dict[str, str], translated: dict[str, str]
) -> tuple[dict[str, str], list[str]]:
    """Mirror the runtime's per-entry English fallback for testability."""
    effective = dict(english)
    diagnostics: list[str] = []
    for key, value in translated.items():
        if key not in english:
            diagnostics.append(f"unknown key: {key}")
        elif placeholders(value, key) != placeholders(english[key], key):
            diagnostics.append(f"placeholder mismatch: {key}")
        else:
            effective[key] = value
    for key in english.keys() - translated.keys():
        diagnostics.append(f"missing key: {key}")
    return effective, diagnostics


def validate(directory: pathlib.Path) -> int:
    english_path = directory / "en-GB.json"
    chinese_path = directory / "zh-CN.json"
    english = read_locale(english_path)
    chinese = read_locale(chinese_path)

    errors: list[str] = []
    missing = sorted(english.keys() - chinese.keys())
    extra = sorted(chinese.keys() - english.keys())
    if missing:
        errors.append("zh-CN missing keys: " + ", ".join(missing))
    if extra:
        errors.append("zh-CN unknown keys: " + ", ".join(extra))

    for key in sorted(english.keys() & chinese.keys()):
        try:
            english_tokens = placeholders(english[key], f"en-GB:{key}")
            chinese_tokens = placeholders(chinese[key], f"zh-CN:{key}")
        except ValidationError as error:
            errors.append(str(error))
            continue
        if english_tokens != chinese_tokens:
            errors.append(
                f"{key}: placeholder names/counts/types differ: "
                f"en-GB={dict(english_tokens)}, zh-CN={dict(chinese_tokens)}"
            )

    track_source = (directory.parent / "TrackUnit.cpp").read_text(
        encoding="utf-8", errors="strict"
    )
    track_validation_literals = (
        'ShowMessage("Gaps must be set before track can be validated")',
        'ShowMessage("Error in RepositionAndMapTrack during TryToConnectTrack',
        'ShowMessage("Please note: the following locations have no platforms',
        'ShowMessage("Please note: the following location has no platforms',
        'ShowMessage("Can\'t have a track element adjacent to a continuation exit")',
        'ShowMessage("Can\'t have an exit signal next to a level crossing',
        'ShowMessage("Can\'t have points, crossover or signal next to buffers',
        'ShowMessage("Can\'t have points, crossover, bridge or signal next to a continuation',
        'ShowMessage("Can\'t have two same-direction signals adjacent',
        'ShowMessage("Bridge next to a signal',
        'ShowMessage("Can\'t have two level crossings adjacent',
        'ShowMessage("Please note that more than one instance of " + NameBeingChecked',
    )
    for literal in track_validation_literals:
        if literal in track_source:
            errors.append(f"hard-coded TrackUnit validation message remains: {literal}")

    # Exercise missing and damaged-entry fallback independently of live files.
    fallback_source = {
        "message.test": "Train {trainId:text} is late by {delay:int} minutes.",
        "message.missing": "English fallback",
    }
    damaged_translation = {
        "message.test": "列车 {trainId:text} 晚点 {delay:time} 分钟。"
    }
    effective, diagnostics = effective_resources(fallback_source, damaged_translation)
    if effective != fallback_source or len(diagnostics) != 2:
        errors.append("internal fallback self-test failed")

    if errors:
        for error in errors:
            print(f"ERROR: {error}", file=sys.stderr)
        return 1
    print(
        f"OK: {len(english)} keys; UTF-8 JSON, key parity, placeholder "
        "contracts, and damaged-entry English fallback verified."
    )
    return 0


def main() -> int:
    default_directory = pathlib.Path(__file__).resolve().parents[2] / "Locales"
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--locales", type=pathlib.Path, default=default_directory,
        help="directory containing en-GB.json and zh-CN.json",
    )
    args = parser.parse_args()
    try:
        return validate(args.locales.resolve())
    except (OSError, ValidationError) as error:
        print(f"ERROR: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
