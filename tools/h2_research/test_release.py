import unittest
from uuid import uuid4

from release import verify_manifest


class ProvenanceTest(unittest.TestCase):
    def test_incompatible_training_code_or_input_order_stops_publication(self):
        archived = {'trainingCodeHash': 'old', 'featureColumns': {'R04': {'h1': ['history', 'h1']}}}
        for changed in ({'trainingCodeHash': 'other'}, {'featureColumns': {'R04': {'h1': ['h1', 'history']}}}):
            with self.subTest(changed=changed):
                def manifest(_requested, _source):
                    return {**archived, **changed}
                with self.assertRaisesRegex(ValueError, 'arşivle eşleşmiyor'):
                    verify_manifest(uuid4(), uuid4(), {}, archived, manifest)

    def test_original_archive_accepts_normalized_tuple_inputs(self):
        archived = {'trainingCodeHash': 'original', 'features': ['minutes']}
        verify_manifest(uuid4(), uuid4(), {}, archived, lambda *_: {**archived, 'features': ('minutes',)})


if __name__ == '__main__':
    unittest.main()
