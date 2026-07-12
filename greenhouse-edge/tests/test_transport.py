"""MqttTransport tests — no broker, no paho: a fake client is injected.

The transport's contract (transport.py): deliver the whole batch or raise
TransportError. For MQTT that means QoS-1 publish acknowledged by the broker.
"""

import json
import unittest

from greenhouse.sync.transport import MqttTransport, TransportError


class FakePublishInfo:
    def __init__(self, published=True, explode=False):
        self._published = published
        self._explode = explode

    def wait_for_publish(self, timeout=None):
        if self._explode:
            raise RuntimeError("socket closed")

    def is_published(self):
        return self._published


class FakeMqttClient:
    def __init__(self, info=None):
        self.info = info or FakePublishInfo()
        self.published = []  # (topic, payload, qos)

    def publish(self, topic, payload, qos):
        self.published.append((topic, payload, qos))
        return self.info


class TestMqttTransport(unittest.TestCase):
    def test_sends_the_batch_as_json_with_qos1(self):
        client = FakeMqttClient()
        t = MqttTransport("unused", topic="greenhouse/events", client=client)

        batch = [{"ts": "2026-07-01T06:00:00", "cultivationId": "c1",
                  "type": "reading", "payload": {"sensor": "soil_moisture"}}]
        t.send(batch)

        topic, payload, qos = client.published[0]
        self.assertEqual(topic, "greenhouse/events")
        self.assertEqual(qos, 1, "QoS 1: the broker must acknowledge delivery")
        self.assertEqual(json.loads(payload), batch)

    def test_unacknowledged_publish_raises(self):
        client = FakeMqttClient(info=FakePublishInfo(published=False))
        t = MqttTransport("unused", client=client)

        with self.assertRaises(TransportError):
            t.send([{"ts": "t", "cultivationId": "c", "type": "reading", "payload": {}}])

    def test_client_error_becomes_transport_error(self):
        # The publisher retries on TransportError; anything else would kill it.
        client = FakeMqttClient(info=FakePublishInfo(explode=True))
        t = MqttTransport("unused", client=client)

        with self.assertRaises(TransportError):
            t.send([{"ts": "t", "cultivationId": "c", "type": "reading", "payload": {}}])


if __name__ == "__main__":
    unittest.main()
