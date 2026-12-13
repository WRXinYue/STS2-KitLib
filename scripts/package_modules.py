#!/usr/bin/env python3
"""Deprecated entry point. Always use the canonical multi-profile packager."""

import sys

from package_bundle import main

if __name__ == "__main__":
    print("Use package_bundle.py for local bundles or release_cli.py build for releases", file=sys.stderr)
    raise SystemExit(main())
