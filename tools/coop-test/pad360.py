#!/usr/bin/python3
"""pad360.py PLAYER COMMAND...: pad.sh, with an Xbox 360 stand-in for the 8BitDo Pro 2 Wired only.

Rewired in Blasphemous does not know that pad (2dc8:3106) and shows numbered button prompts. This makes
a virtual "Microsoft X-Box 360 pad" with exactly the Xbox 360 buttons and axes, forwards the real pad
to it, and has pad.sh show only that one to the game. It ends with the game. No rumble.

It is opt-in: only for player 1, only while publish/pad360-on exists (coop-test.sh --8bitdo), and only
for 2dc8:3106. Everything else, and any problem here, is plain pad.sh.
Needs python3-evdev and write access to /dev/uinput. The outcome is kept in publish/pad360-p1.log.

coop-test.sh starts player 1 through this, so Steam needs no launch option.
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
ONLY = (0x2DC8, 0x3106)  # 8BitDo Pro 2 Wired
PUBLISH = os.path.join(os.path.dirname(os.path.realpath(__file__)), "..", "..", "publish")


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
    # Only what an Xbox 360 pad has: the game tells pads apart by their buttons and axes, so an
    # extra one that a driver adds would make it an unknown pad again.
    buttons = [codes.BTN_A, codes.BTN_B, codes.BTN_X, codes.BTN_Y, codes.BTN_TL, codes.BTN_TR,
               codes.BTN_SELECT, codes.BTN_START, codes.BTN_MODE, codes.BTN_THUMBL, codes.BTN_THUMBR]
    axes = (codes.ABS_X, codes.ABS_Y, codes.ABS_Z, codes.ABS_RX, codes.ABS_RY, codes.ABS_RZ,
            codes.ABS_HAT0X, codes.ABS_HAT0Y)
    # The real pad's driver already filters jitter; a second filter would alter small stick moves.
    events = {codes.EV_KEY: buttons,
              codes.EV_ABS: [(axis, info._replace(fuzz=0))
                             for axis, info in pad.capabilities()[codes.EV_ABS] if axis in axes]}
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
    try:
        with open(os.path.join(PUBLISH, f"pad360-p{player}.log"), "w") as log:
            log.write(f"{time.strftime('%F %T')} {text}\n")
    except OSError:
        pass


def main():
    if len(sys.argv) < 3:
        sys.exit("usage: pad360.py PLAYER COMMAND...")
    player, command = sys.argv[1], sys.argv[2:]
    plain = [PAD_SH, player, *command]
    if player != "1":
        os.execv(PAD_SH, plain)
    if not os.path.exists(os.path.join(PUBLISH, "pad360-on")):
        note(player, "using pad.sh alone: started without --8bitdo")
        os.execv(PAD_SH, plain)
    try:
        import evdev
        path = find_pad(player)
        pad = evdev.InputDevice(path or "")
        found = f"{pad.info.vendor:04x}:{pad.info.product:04x}"
        if (pad.info.vendor, pad.info.product) != ONLY:
            note(player, f"using pad.sh alone: the pad is {found}, not the 8BitDo")
            pad.close()
            os.execv(PAD_SH, plain)
        codes = evdev.ecodes
        had = [len(pad.capabilities().get(kind, [])) for kind in (codes.EV_KEY, codes.EV_ABS)]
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
    note(player, f"Xbox 360 stand-in running for {os.path.basename(path)} "
                 f"({found}, {had[0]} buttons, {had[1]} axes)")
    forward(evdev, pad, player, virtual, game)
    virtual.close()
    sys.exit(game.returncode if game.returncode >= 0 else 128 - game.returncode)


if __name__ == "__main__":
    main()
