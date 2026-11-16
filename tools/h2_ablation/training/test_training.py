import unittest
from pathlib import Path
import sys

sys.path.insert(0,str(Path(__file__).resolve().parent))
import numpy as np
from checkpoint import pack, unpack
from design import BASE, CARD, COMPONENTS, CURRENT, DELTA, FULL, GROUPS, INTERACTIONS, PAIRS, RAW, VARIANTS


class StudyDesignTest(unittest.TestCase):
    def test_all_primary_and_component_pairs_change_inputs_at_fixed_baseline(self):
        self.assertEqual((len(GROUPS),len(COMPONENTS),len(VARIANTS)), (8,11,29))
        self.assertEqual(len(set(FULL)),len(FULL))
        for group, pairs in PAIRS.items():
            with self.subTest(group=group):
                for without,with_group in pairs.values():
                    self.assertLess(set(VARIANTS[without]),set(VARIANTS[with_group]))
        self.assertEqual(PAIRS["deviations"]["add"],["add_production","add_deviations"])
        self.assertEqual(PAIRS["q4"]["add"],["add_margin","add_q4"])
        self.assertEqual(len({frozenset(cols) for cols in VARIANTS.values()}),len(VARIANTS))
        for key,(_group,_label,cols) in COMPONENTS.items():
            self.assertSetEqual(set(FULL)-set(VARIANTS["drop_"+key]),set(cols))

    def test_removing_parents_removes_deterministically_derived_features(self):
        without_h1 = set(VARIANTS["drop_h1"])
        self.assertFalse(without_h1.intersection((*CURRENT,*DELTA,"quarterDelta","h1Delta")))
        self.assertFalse(without_h1.intersection(c for c in INTERACTIONS if not c.startswith("starter_")))
        self.assertTrue(set(CARD).issubset(without_h1))
        self.assertFalse(set(VARIANTS["drop_production"]).intersection((*RAW,*DELTA)))
        self.assertTrue(set(RAW).issubset(VARIANTS["drop_deviations"]))

    def test_packet_round_trip_preserves_ids_float64_and_missing_forecast(self):
        ids = np.array([[5311,213,475],[5311,213,615]],dtype=np.int64)
        scores = np.array([637.235762,np.nan])
        packet = unpack(pack(ids,scores))
        self.assertEqual(packet.dtype.names,("game","team","player","prediction"))
        self.assertTrue(np.isnan(packet["prediction"][1]))
        self.assertEqual(packet["prediction"][0],scores[0])
        np.testing.assert_array_equal(packet["player"],ids[:,2])


if __name__ == "__main__":
    unittest.main()
