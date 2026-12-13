"""Shared names for the dual-profile distribution."""

from __future__ import annotations

import json
from pathlib import Path

from lib.mod_products import PRODUCTS


def read_product_version(repo_root: Path, product_id: str) -> str:
    if product_id not in PRODUCTS:
        raise ValueError(f"Unknown product: {product_id}")
    manifest = repo_root / PRODUCTS[product_id].manifest_path.name
    data = json.loads(manifest.read_text(encoding="utf-8"))
    return str(data["version"])


def product_zip_name(product_id: str, version: str) -> str:
    return f"{product_id}-v{version}.zip"


def product_zip_path(repo_root: Path, product_id: str, version: str) -> Path:
    return repo_root / "build" / product_zip_name(product_id, version)


def mod_zip_name(version: str) -> str:
    return product_zip_name("KitLib", version)
