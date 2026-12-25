#!/usr/bin/python3
"""pad360.py PLAYER COMMAND...: pad.sh, for a controller that the game does not know.
pad360.py --wait PLAYER: return once that player's controller is connected and on.

Rewired in Blasphemous predates newer pads (such as the 8BitDo Pro 2, 2dc8:3106) and shows them as an
unknown controller with numbered button prompts. This makes a virtual "Microsoft X-Box 360 pad" with
the same buttons and axes, forwards the real pad to it, and has pad.sh show only that one to the game.
It ends with the game. No rumble.

A real Xbox 360 pad, a missing pad, or any problem here falls back to plain pad.sh.
Needs python3-evdev and write access to /dev/uinput.

Steam launch option:  /path/to/tools/coop-test/pad360.py 1 ./start_blas1_modded.sh # %command%
Player 2: start-player2.sh calls it in place of pad.sh.
A pad that shows up under another vendor ID (a mode switch) is still found, by its serial number.
COOP_DIR is the folder with pad.sh and pads.conf; PAD_SOURCE overrides the controller, for tests.
"""
import glob
import os
import pwd
import re
import select
import signal
import subprocess
import sys
import time

COOP_DIR = os.environ.get("COOP_DIR", os.path.join(
    pwd.getpwuid(os.getuid()).pw_dir, "Public/ClaudeHome/blasphemous-coop"))  # player 2 runs with its own HOME
PAD_SH = os.path.join(COOP_DIR, "pad.sh")
XBOX360 = (0x045E, 0x028E)


BY_ID = "/dev/input/by-id/usb-"
EVENT, JS = "-event-joystick", "-joystick"


def find_pad(player):
    """The event link of the player's controller, or None while it is off or unplugged."""
    if "PAD_SOURCE" in os.environ:
        return os.environ["PAD_SOURCE"]
    with open(os.path.join(COOP_DIR, "pads.conf")) as conf:
        name = re.search(rf"^PLAYER{player}_PAD=(\S+)", conf.read(), re.M).group(1)
    exact = BY_ID + name + EVENT
    if os.path.exists(exact):
        return exact
    serial = name.rpartition("_")[2]
    if len(serial) < 8:
        return None
    return next(iter(sorted(glob.glob(f"{BY_ID}*_{serial}{EVENT}"))), None)


def wait_for_pad(player):
    told = False
    while not find_pad(player):
        if not told:
            print(f"Player {player}'s controller is not connected. Plug it in or turn it on "
                  "(Ctrl+C to stop).", flush=True)
            told = True
        time.sleep(1)
    print(f"Player {player}'s controller: {os.path.basename(find_pad(player) or '')}", flush=True)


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


def forward(evdev, pad, player, virtual, game):
    """Copy the real pad's events to the virtual one until the game ends; survives a replug."""
    caps = pad.capabilities()
    while game.poll() is None:
        if pad is None:
            time.sleep(1)
            try:
                pad = evdev.InputDevice(find_pad(player) or "")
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


def note(player, text):
    """Steam hides what its launch options print, so keep the outcome next to the build."""
    folder = os.path.join(os.path.dirname(os.path.realpath(__file__)), "..", "..", "publish")
    try:
        with open(os.path.join(folder, f"pad360-p{player}.log"), "w") as log:
            log.write(f"{time.strftime('%F %T')} {text}\n")
    except OSError:
        pass


def main():
    if len(sys.argv) < 3:
        sys.exit("usage: pad360.py PLAYER COMMAND... | --wait PLAYER")
    if sys.argv[1] == "--wait":
        wait_for_pad(sys.argv[2])
        return
    player = sys.argv[1]
    plain = [PAD_SH, *sys.argv[1:]]

    try:
        import evdev

        path = find_pad(player)
        if not path:
            raise RuntimeError("the controller is not connected")
        pad = evdev.InputDevice(path)
        if (pad.info.vendor, pad.info.product) == XBOX360:
            # pads.conf may hold its other name, so pass on where it is.
            os.environ.setdefault("PAD_EVENT", path)
            os.environ.setdefault("PAD_JS", path.replace(EVENT, JS))
            raise RuntimeError("already an Xbox 360 pad")
        virtual = create_virtual(evdev, pad)
        event, js = nodes_of(virtual)
    except Exception as error:
        print(f"pad360: using pad.sh alone: {error}", file=sys.stderr)
        note(player, f"using pad.sh alone: {error}")
        os.execv(PAD_SH, plain)

    game = subprocess.Popen(plain, start_new_session=True,
                            env={**os.environ, "PAD_EVENT": event, "PAD_JS": js})
    for number in (signal.SIGTERM, signal.SIGINT, signal.SIGHUP):
        signal.signal(number, lambda received, _: stop(game, received))
    note(player, f"Xbox 360 stand-in running for {os.path.basename(path)}")
    forward(evdev, pad, player, virtual, game)
    virtual.close()
    sys.exit(game.returncode if game.returncode >= 0 else 128 - game.returncode)


if __name__ == "__main__":
    main()
