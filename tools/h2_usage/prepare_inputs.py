"""Reconstruct pinned R13 input features from their R12 source snapshots."""
import argparse
from pathlib import Path
import sys
import uuid

sys.path.insert(0,str(Path(__file__).resolve().parents[1] / "h2_tuning" / "training"))
from inputs import prepare


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace",required=True,type=Path)
    parser.add_argument("--ablation",type=uuid.UUID,default=uuid.UUID("c5cd5a0e-ce23-5731-b1d7-c762fbb9c014"))
    args = parser.parse_args()
    prepare(args.workspace,args.ablation)
