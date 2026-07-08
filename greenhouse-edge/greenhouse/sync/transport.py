"""Transport for shipping Twin events to the server.

Abstraction so the publisher does not care *how* events travel. `RestTransport`
is the Slice-1 implementation (stdlib urllib, zero deps). A later slice adds
`MqttTransport` behind the same interface without touching the publisher.

Any delivery failure (server down, network error, non-200) is raised as
`TransportError`. The publisher treats that as "not delivered, retry later" —
it never crashes the control loop.
"""

from __future__ import annotations

import json
import urllib.error
import urllib.request
from abc import ABC, abstractmethod


class TransportError(Exception):
    """Raised when a batch could not be confirmed delivered."""


class Transport(ABC):
    @abstractmethod
    def send(self, events: list[dict]) -> None:
        """Deliver a batch, or raise TransportError. Must be all-or-nothing."""


class RestTransport(Transport):
    def __init__(self, url: str, timeout: float = 5.0) -> None:
        self.url = url
        self.timeout = timeout

    def send(self, events: list[dict]) -> None:
        data = json.dumps(events).encode("utf-8")
        req = urllib.request.Request(
            self.url, data=data,
            headers={"Content-Type": "application/json"}, method="POST",
        )
        try:
            with urllib.request.urlopen(req, timeout=self.timeout) as resp:
                if resp.status != 200:
                    raise TransportError(f"server returned HTTP {resp.status}")
        except urllib.error.HTTPError as e:
            raise TransportError(f"HTTP {e.code}: {e.reason}") from e
        except (urllib.error.URLError, OSError) as e:
            raise TransportError(f"connection failed: {e}") from e
