"""TwinPublisher (outbox) tests.

The publisher is the DEC-004 resilience boundary: it must never lose events and
must keep retrying when the server is down. These use a fake transport so no
server is required.
"""

import os
import tempfile
import unittest
from datetime import datetime

from greenhouse.sync.publisher import BackgroundPublisher, TwinPublisher
from greenhouse.sync.transport import Transport, TransportError
from greenhouse.twin import events
from greenhouse.twin.event_log import EventLog


class FakeTransport(Transport):
    def __init__(self):
        self.batches = []
        self.fail = False

    def send(self, events_batch):
        if self.fail:
            raise TransportError("simulated server down")
        self.batches.append(events_batch)

    @property
    def all_sent(self):
        return [e for batch in self.batches for e in batch]


def make_log():
    return EventLog(":memory:")


def add_events(log, n, cid="cult-test"):
    t = datetime(2026, 7, 1, 6, 0, 0)
    for i in range(n):
        log.append(events.reading(t, cid, "soil_moisture", 40.0 + i, "%", "ok"))


class TestPublisher(unittest.TestCase):
    def test_publishes_and_advances_watermark(self):
        log = make_log()
        self.addCleanup(log.close)
        add_events(log, 3)
        t = FakeTransport()
        pub = TwinPublisher(log, t, batch_size=200)

        rep = pub.publish_once()
        self.assertTrue(rep.ok)
        self.assertEqual(rep.sent, 3)
        self.assertEqual(rep.buffered, 0)
        self.assertEqual(len(t.all_sent), 3)

        # Nothing new -> second call sends zero.
        rep2 = pub.publish_once()
        self.assertEqual(rep2.sent, 0)
        self.assertEqual(len(t.all_sent), 3)

    def test_failure_retains_and_retries(self):
        log = make_log()
        self.addCleanup(log.close)
        add_events(log, 2)
        t = FakeTransport()
        t.fail = True
        pub = TwinPublisher(log, t, batch_size=200)

        rep = pub.publish_once()
        self.assertFalse(rep.ok)
        self.assertEqual(rep.sent, 0)
        self.assertEqual(rep.buffered, 2)
        self.assertEqual(log.get_watermark(), 0, "watermark must not advance on failure")

        # Server comes back -> the same events are retried and delivered.
        t.fail = False
        rep2 = pub.publish_once()
        self.assertTrue(rep2.ok)
        self.assertEqual(rep2.sent, 2)
        self.assertEqual(len(t.all_sent), 2)

    def test_only_new_events_after_publish(self):
        log = make_log()
        self.addCleanup(log.close)
        add_events(log, 2)
        t = FakeTransport()
        pub = TwinPublisher(log, t, batch_size=200)
        pub.publish_once()

        add_events(log, 3)  # three more arrive later
        rep = pub.publish_once()
        self.assertEqual(rep.sent, 3, "should only ship the new events")
        self.assertEqual(len(t.all_sent), 5)

    def test_drain_batches_in_order(self):
        log = make_log()
        self.addCleanup(log.close)
        add_events(log, 5)
        t = FakeTransport()
        pub = TwinPublisher(log, t, batch_size=2)  # forces multiple batches

        rep = pub.drain()
        self.assertTrue(rep.ok)
        self.assertEqual(rep.sent, 5)
        self.assertEqual(rep.buffered, 0)
        # Events must arrive oldest-first: moisture values 40..44 in order.
        values = [e["payload"]["value"] for e in t.all_sent]
        self.assertEqual(values, [40.0, 41.0, 42.0, 43.0, 44.0])

    def test_wire_format_matches_server_dto(self):
        log = make_log()
        self.addCleanup(log.close)
        add_events(log, 1)
        t = FakeTransport()
        TwinPublisher(log, t).publish_once()
        wire = t.all_sent[0]
        self.assertEqual(set(wire.keys()), {"ts", "cultivationId", "type", "payload"})
        self.assertIsInstance(wire["payload"], dict)


class TestBackgroundPublisher(unittest.TestCase):
    """The background publisher must deliver everything without the caller
    ever driving a drain on the control-loop thread."""

    def _tmp_db(self):
        fd, path = tempfile.mkstemp(suffix=".db")
        os.close(fd)
        self.addCleanup(lambda: os.path.exists(path) and os.remove(path))
        return path

    def test_delivers_all_events_by_stop(self):
        path = self._tmp_db()
        log = EventLog(path, check_same_thread=False)
        self.addCleanup(log.close)
        add_events(log, 4)

        t = FakeTransport()
        bg = BackgroundPublisher(TwinPublisher(log, t), interval_seconds=0.05)
        bg.start()
        rep = bg.stop()  # joins the thread and does a final catch-up drain

        self.assertTrue(rep.ok)
        self.assertEqual(rep.buffered, 0)
        self.assertEqual(len(t.all_sent), 4)

    def test_thread_survives_a_non_transport_exception(self):
        # TransportError is handled inside publish_once; anything else (e.g. a
        # broken SQLite handle) used to kill the thread silently — the loop
        # kept running while the backlog grew with no signal.
        class ExplodesOnce:
            def __init__(self, inner):
                self.inner = inner
                self.exploded = False

            def drain(self):
                if not self.exploded:
                    self.exploded = True
                    raise RuntimeError("sqlite handle gone")
                return self.inner.drain()

        path = self._tmp_db()
        log = EventLog(path, check_same_thread=False)
        self.addCleanup(log.close)
        add_events(log, 3)

        t = FakeTransport()
        bg = BackgroundPublisher(ExplodesOnce(TwinPublisher(log, t)), interval_seconds=0.05)
        bg.start()
        rep = bg.stop()

        self.assertTrue(rep.ok)
        self.assertEqual(len(t.all_sent), 3, "one bad cycle must not stop delivery forever")

    def test_buffers_when_server_down_then_recovers(self):
        path = self._tmp_db()
        log = EventLog(path, check_same_thread=False)
        self.addCleanup(log.close)
        add_events(log, 3)

        t = FakeTransport()
        t.fail = True
        bg = BackgroundPublisher(TwinPublisher(log, t), interval_seconds=0.05)
        bg.start()
        down = bg.stop()
        self.assertFalse(down.ok)
        self.assertEqual(len(t.all_sent), 0)
        self.assertEqual(log.get_watermark(), 0, "watermark must not advance while down")

        # Server recovers; a fresh background pass delivers the buffered events.
        t.fail = False
        bg2 = BackgroundPublisher(TwinPublisher(log, t), interval_seconds=0.05)
        bg2.start()
        up = bg2.stop()
        self.assertTrue(up.ok)
        self.assertEqual(len(t.all_sent), 3)


if __name__ == "__main__":
    unittest.main()
