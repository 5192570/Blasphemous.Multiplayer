#!/bin/sh
# The Xbox 360 stand-in is gone. This only hands over to pad.sh, which gives each copy its own
# controller, so that a Steam launch option or start-player2.sh still naming this file keeps working.
exec "${COOP_DIR:-$HOME/Public/ClaudeHome/blasphemous-coop}/pad.sh" "$@"
