"""Network helpers. Never return remote errors, presigned URLs or request headers to the CLI."""

import json
import time
import urllib.error
import urllib.request
from urllib.parse import urlsplit

from lib.release_store import ReleaseError, require


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def request(url, *, method="GET", data=None, headers=None, retry=False, timeout=30):
    require(urlsplit(url).scheme == "https", "Expected HTTPS")
    req = urllib.request.Request(url, data=data, headers=headers or {}, method=method)
    for attempt in range(3):
        try:
            with urllib.request.build_opener(NoRedirect).open(req, timeout=timeout) as res:
                return res.read(), res.headers
        except urllib.error.HTTPError as exc:
            status = exc.code
            # Some public Steam pages briefly point back to the exact same URL.
            # Retry our original read only. Never follow a new location or replay a write.
            same_page = (
                status == 302
                and method == "GET"
                and not any(k.lower() in ("authorization", "apikey", "cookie") for k in (headers or {}))
                and url.startswith("https://steamcommunity.com/sharedfiles/filedetails/changelog/")
                and exc.headers.get("Location") == url
            )
            transient = same_page or status in (408, 429, 500, 502, 503, 504)
            exc.close()
        except (OSError, TimeoutError):
            status = "transport"
            transient = True
        if not retry or not transient or attempt == 2:
            raise ReleaseError(f"Remote request failed ({status})") from None
        time.sleep(2**attempt)


def get_json(url, **kwargs):
    return json.loads(request(url, **kwargs)[0])
