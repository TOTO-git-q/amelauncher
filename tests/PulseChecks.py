"""Read-only offline checks for the native input decoder, no device opened."""
from ctypes import (
    WinDLL, byref, c_int, c_uint16, c_uint32, c_uint64, c_float, c_ubyte, POINTER
)
from math import cos, radians, sin
from pathlib import Path


def require(condition, message):
    if not condition:
        raise AssertionError(message)


def main():
    dll = WinDLL(str(Path(__file__).resolve().parents[1] / 'dist' / 'runtime' / 'ame_kernel.dll'))
    decode = dll.AmePulseTestDecode
    decode.argtypes = [c_int, c_uint16, c_uint16, POINTER(c_ubyte), c_int,
                       POINTER(c_uint64), POINTER(c_uint32)]
    decode.restype = c_int
    project = dll.AmePulseProjectPolar
    project.argtypes = [c_float, c_float]
    project.restype = c_uint64

    def unpack(data):
        touch, buttons = c_uint64(), c_uint32()
        raw = (c_ubyte * len(data))(*data)
        success = decode(1, 0x0E8F, 0x1224, raw, len(raw), byref(touch), byref(buttons))
        return bool(success), touch.value, buttons.value

    for i in range(8):
        require(unpack(bytes(i)) == (False, 0, 0), 'short packet accepted')
        require(unpack([0]*6+[1 << i, 0]) == (True, 0, 1 << i), f'button {i+1}')
    for n in (8, 64, 128):
        full = bytes([0, 255, 255, 255, 255, 255, 255, 0]) + bytes(n-8)
        require(unpack(full) == (True, (1 << 34)-1, 255), f'all zones {n}B')
        require(unpack(bytes(n)) == (True, 0, 0), 'release not cleared')
    # All 34 independent report bits, cross-checked with normalized polar coordinates.
    for field, first, count, radius, start in [
        (1, 0, 8, .9, 22.5), (2, 8, 8, .4, 22.5), (3, 16, 2, .1, 90),
        (4, 18, 8, .9, 0), (5, 26, 8, .65, 0)
    ]:
        for i in range(count):
            raw = bytearray(8)
            raw[field] = 1 << i
            expected = 1 << (first+i)
            angle = radians(start+i*360/count)
            require(unpack(raw) == (True, expected, 0), f'raw zone {first+i}')
            require(project(radius*sin(angle), radius*cos(angle)) == expected,
                    f'polar zone {first+i}')
    require(project(1, 1) == 0, 'outside touch circle')
    # Consecutive positions on the outer ring must not leave holes or create chords.
    for degree in range(3600):
        angle = radians(degree/10)
        mask = project(.9*sin(angle), .9*cos(angle))
        require(0 < mask < 1 << 34 and not (mask & (mask-1)), f'ring {degree}')
    print('Maimoller reports 8/64/128 B, 8 buttons, 34 zones, 3600 ring points OK')


if __name__ == '__main__':
    main()
