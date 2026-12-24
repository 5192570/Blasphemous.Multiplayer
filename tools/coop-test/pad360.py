#!/usr/bin/python3
"""pad360.py PLAYER COMMAND...: pad.sh, for a controller that the game does not know.

Rewired in Blasphemous predates newer pads (such as the 8BitDo Pro 2, 2dc8:3106) and shows them as an
unknown controller with numbered button prompts. This makes a virtual "Microsoft X-Box 360 pad" with
the same buttons and axes, forwards the real pad to it, and has pad.sh show only that one to the game.
It ends with the game. No rumble.

A real Xbox 360 pad, a missing pad, or any problem here falls back to plain pad.sh.
Needs python3-evdev and write access to /dev/uinput.

Steam launch option:  /path/to/tools/coop-test/pad360.py 1 ./start_blas1_modded.sh # %command%
COOP_DIR is the folder with pad.sh and pads.conf; PAD_SOURCE overrides the controller, for tests.
"""
import glob
import os
import re
import select
import signal
import subprocess
import sys
import time

COOP_DIR = os.environ.get("COOP_DIR", os.path.expanduser("~/Public/ClaudeHome/blasphemous-coop"))
PAD_SH = os.path.join(COOP_DIR, "pad.sh")
XBOX360 = (0x045E, 0x028E)


def source_path(player):
    if "PAD_SOURCE" in os.environ:
        return os.environ["PAD_SOURCE"]
    with open(os.path.join(COOP_DIR, "pads.conf")) as conf:
        name = re.search(rf"^PLAYER{player}_PAD=(\S+)", conf.read(), re.M).group(1)
    return f"/dev/input/by-id/usb-{name}-event-joystick"


def nodes_of(virtual):
    """The virtual pad's event and js nodes, once udev has made them accessible."""
    event = virtual.device.path
    for _ in range(50):
        js = glob.glob(f"/sys/class/input/{os.path.basename(event)}/device/js*")
        if js:
            js = "/dev/input/" + os.path.basename(js[0])
            if os.access(event, os.R_OK | os.W_OK) and os.access(js, os.R_OK):
                return event, js
        time.sleep(0.1)
    raise RuntimeError("the virtual pad's device nodes did not become accessible")


def create_virtual(evdev, pad):
    codes = evdev.ecodes
    events = {t: c for t, c in pad.capabilities().items() if t in (codes.EV_KEY, codes.EV_ABS)}
    # The real pad's driver already filters jitter; a second filter would alter small stick moves.
    events[codes.EV_ABS] = [(axis, info._replace(fuzz=0)) for axis, info in events[codes.EV_ABS]]
    return evdev.UInput(events, name="Microsoft X-Box 360 pad", vendor=XBOX360[0],
                        product=XBOX360[1], version=0x0114, bustype=codes.BUS_USB)


def release_all(evdev, virtual, pad_caps):
    """Nothing stays held when the real pad is unplugged."""
    codes = evdev.ecodes
    for key in pad_caps.get(codes.EV_KEY, []):
        virtual.write(codes.EV_KEY, key, 0)
    for axis, _ in pad_caps.get(codes.EV_ABS, []):
        virtual.write(codes.EV_ABS, axis, 0)
    virtual.syn()


def forward(evdev, pad, path, virtual, game):
    """Copy the real pad's events to the virtual one until the game ends; survives a replug."""
    caps = pad.capabilities()
    while game.poll() is None:
        if pad is None:
            time.sleep(1)
            try:
                pad = evdev.InputDevice(path)
            except OSError:
                pass
            continue
        try:
            if select.select([pad], [], [], 1)[0]:
                for event in pad.read():
                    virtual.write_event(event)
        except OSError:
            pad.close()
            pad = None
            release_all(evdev, virtual, caps)


def stop(game, number):
    """bwrap does not pass signals on, so signal everything that it started too."""
    try:
        os.killpg(game.pid, number)
    except ProcessLookupError:
        pass


def main():
    if len(sys.argv) < 3:
        sys.exit("usage: pad360.py PLAYER COMMAND...")
    plain = [PAD_SH, *sys.argv[1:]]

    try:
        import evdev

        path = source_path(sys.argv[1])
        pad = evdev.InputDevice(path)
        if (pad.info.vendor, pad.info.product) == XBOX360:
            raise RuntimeError("already an Xbox 360 pad")
        virtual = create_virtual(evdev, pad)
        event, js = nodes_of(virtual)
    except Exception as error:
        print(f"pad360: using pad.sh alone: {error}", file=sys.stderr)
        os.execv(PAD_SH, plain)

    game = subprocess.Popen(plain, start_new_session=True,
                            env={**os.environ, "PAD_EVENT": event, "PAD_JS": js})
    for number in (signal.SIGTERM, signal.SIGINT, signal.SIGHUP):
        signal.signal(number, lambda received, _: stop(game, received))
    forward(evdev, pad, path, virtual, game)
    virtual.close()
    sys.exit(game.returncode if game.returncode >= 0 else 128 - game.returncode)


if __name__ == "__main__":
    main()
