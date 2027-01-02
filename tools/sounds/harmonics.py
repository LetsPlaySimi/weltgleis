"""Measures a steady tone: harmonics.py FOLDER NAME FROM TO HERTZ. Prints its pitch and how loud each harmonic is, in dB of all of them together.

Needs the same packages as prepare.sh. The numbers of the horns in prepare.py are from
    harmonics.py FOLDER MRTMHKDa39Q 7.35 7.95 410
    harmonics.py FOLDER MRTMHKDa39Q 8.35 9.0 690
"""
import sys

from kit import RATE, harmonics, load

folder, name, a, b, pitch = sys.argv[1:]
pitch, level = harmonics(load(folder, name)[int(float(a) * RATE):int(float(b) * RATE)], float(pitch))
print(f"{pitch:.1f} Hz:", ", ".join(f"{v:.0f}" for v in level))
