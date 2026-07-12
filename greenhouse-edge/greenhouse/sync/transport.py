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


class MqttTransport(Transport):
    """Ships batches over MQTT with QoS 1 — the broker acknowledges the publish.

    The server side subscribes with a persistent session, so the broker queues
    messages while the server is down; together with the edge outbox this keeps
    the at-least-once guarantee end to end.

    paho-mqtt (requirements.txt) is imported lazily, so the stdlib-only
    simulation never needs it. Tests inject a fake ``client``.
    """

    def __init__(self, host: str, port: int = 1883, topic: str = "greenhouse/events",
                 timeout: float = 5.0, client=None) -> None:
        self.topic = topic
        self.timeout = timeout
        if client is None:
            import paho.mqtt.client as mqtt  # lazy: only --transport mqtt needs it
            client = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2)
            client.connect(host, port)
            client.loop_start()  # network thread; publish() acks arrive on it
        self._client = client

    def send(self, events: list[dict]) -> None:
        payload = json.dumps(events).encode("utf-8")
        try:
            info = self._client.publish(self.topic, payload, qos=1)
            info.wait_for_publish(timeout=self.timeout)
        except Exception as e:
            raise TransportError(f"mqtt publish failed: {e}") from e
        if not info.is_published():
            raise TransportError("mqtt publish not acknowledged by the broker")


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
