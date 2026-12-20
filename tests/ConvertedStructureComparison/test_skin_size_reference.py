import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'scripts'))
from skin_size_reference import recovered_skin_size


def transform(name, parent, *, x=0., scale=1.):
    return dict(parent=parent, name=name, originalSource=dict(guid='model'),
                localPosition=dict(x=x, y=0., z=0.), localScale=dict(x=scale, y=scale, z=scale),
                localRotation=dict(x=0., y=0., z=0., w=1.))


class SkinReferenceTest(unittest.TestCase):
    def setUp(self):
        self.sources = {'r': transform('Root', '', scale=2.), 'a': transform('A', 'r'),
                        'b': transform('B', 'a', x=4.)}
        self.renderer = dict(id='tail', mesh=dict(guid='model', fileId='42'), bones=['a', 'b'])
        self.recovered = {2: 'b'}
        self.palette = (['A', 'unused', 'B'], [0, 2])
        self.record = dict(mesh=self.renderer['mesh'].copy(), names=self.palette[0].copy(), vertices=[
            [dict(bone=0, weight=1., point=[0., 0., 0.])],
            [dict(bone=0, weight=.25, point=[0., 0., 0.]), dict(bone=2, weight=.25, point=[0., 2., 0.])]])

    def measure(self):
        return recovered_skin_size(dict(fbxSkinVertices={'tail': self.record}), self.renderer,
                                   self.palette, self.recovered, self.sources)

    def test_unity_pose_and_normalized_source_weights(self):
        self.assertEqual(self.measure(), dict(sizeMeters=[4., 2., 0.], weightedVertices=2))
        self.sources['b']['localRotation'] = dict(x=0., y=0., z=1., w=0.)
        self.sources['b']['localPosition']['y'] = 2.
        self.assertEqual(self.measure()['sizeMeters'], [4., 0., 0.])

    def test_requires_exact_mesh_palette_and_recovered_targets(self):
        self.assertIsNone(recovered_skin_size({}, self.renderer, self.palette, self.recovered, self.sources))
        self.record['mesh']['fileId'] = '43'
        self.assertIsNone(self.measure())
        self.record['mesh']['fileId'] = '42'
        self.record['names'].reverse()
        self.assertIsNone(self.measure())
        self.record['names'].reverse()
        self.recovered[2] = 'a'
        self.assertIsNone(self.measure())
        self.recovered.clear()
        self.assertIsNone(self.measure())

    def test_incomplete_or_invalid_influences_are_not_evidence(self):
        original = self.record['vertices'][1]
        for bad in ([], [None], [original[0]], [original[1]] * 2, [dict(original[1], bone=1)],
                    [dict(original[1], weight=-1.)], [dict(original[1], point=[0., 0., float('nan')])]):
            with self.subTest(bad=bad):
                self.record['vertices'][1] = bad
                self.assertIsNone(self.measure())


if __name__ == '__main__':
    unittest.main()
