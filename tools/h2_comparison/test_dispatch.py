import unittest
from unittest.mock import MagicMock, patch
import uuid

import r09_worker
import runner
import worker


class WorkerRoutingTests(unittest.TestCase):
    def test_entrypoint_routes_from_the_saved_request(self):
        run_id = uuid.uuid4()
        for request, expected in [({}, worker), ({"scope": "R04-R08"}, worker), ({"scope": "R09"}, r09_worker)]:
            with self.subTest(request=request), patch.object(expected, "run") as train:
                conn = MagicMock()
                conn.execute.return_value.fetchone.return_value = (request,)
                runner.run(conn, run_id, 2)
                train.assert_called_once_with(conn, run_id, 2)
        with self.assertRaises(ValueError):
            runner.select_engine({"scope": "unsupported"})

    def test_routing_code_is_outside_the_existing_training_fingerprints(self):
        archived = [(worker, {}, "cd2988740fb8da16ac4618f7c279806a26608122c47bac9e1217ecfa3ab1d2a5"),
                    (r09_worker, {"scope": "R09"}, "c74dbaccc83fc75c9246a00c157a3717663d92a04fe99023fc1fc262d4ad0809")]
        for engine, request, expected in archived:
            with self.subTest(request=request):
                self.assertEqual(engine.settings(request, "source")["trainingCodeHash"], expected)
