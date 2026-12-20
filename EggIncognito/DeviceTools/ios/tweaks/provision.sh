#!/usr/bin/env bash
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
host=${1:-}
key=${2:-}
port=${3:-22}
if [ -z "$host" ] || [ -z "$key" ]; then
  echo "usage: provision.sh <host> <root-ssh-key> [port]" >&2
  exit 2
fi

lib=/var/jb/Library/MobileSubstrate/DynamicLibraries
log=/var/mobile/eggupdate.log
roothome=/var/jb/var/root
opts=(-i "$key" -o StrictHostKeyChecking=no -o BatchMode=yes)

dev() { ssh -p "$port" "${opts[@]}" "root@$host" "$@"; }
push() { scp -P "$port" "${opts[@]}" "$1" "root@$host:$2"; }
step() { echo "== $1"; }
fail() { echo "failed: $1" >&2; exit 1; }

armed_count() {
  local n
  n=$(dev "grep -c 'trigger watch armed' $log 2>/dev/null || true")
  echo "${n:-0}"
}

install_tweak() {
  local tweak=$1 dylib=$2
  shift 2
  step "build $tweak"
  bash "$here/build.sh" "$tweak" "$@"
  local deb
  deb=$(ls -t "$here/$tweak"/packages/*.deb | head -1)
  step "install $(basename "$deb")"
  push "$deb" "/tmp/$tweak.deb"
  dev "dpkg -i /tmp/$tweak.deb && rm -f /tmp/$tweak.deb"
  dev "test -f $lib/$dylib" || fail "$lib/$dylib is missing after install"
}

step "root ssh on $host:$port"
if ! dev true; then
  step "install the root key through mobile"
  pub=$(ssh-keygen -y -f "$key")
  ssh -t -p "$port" -o PubkeyAuthentication=no -o StrictHostKeyChecking=no "mobile@$host" \
    "sudo sh -c 'mkdir -p $roothome/.ssh && { grep -qxF \"$pub\" $roothome/.ssh/authorized_keys 2>/dev/null || echo \"$pub\" >> $roothome/.ssh/authorized_keys; } && chmod 700 $roothome/.ssh && chmod 600 $roothome/.ssh/authorized_keys'"
  dev true || fail "root key login is still refused after installing the key in $roothome/.ssh. The app uses the same login."
fi

step "uiopen"
dev "command -v uiopen >/dev/null" || fail "uiopen is missing. It ships with Procursus uikittools-ng."

step "ellekit"
if ! dev "dpkg -s ellekit 2>/dev/null | grep -q 'install ok installed'"; then
  dev "apt-get install -y ellekit" || true
  dev "dpkg -s ellekit 2>/dev/null | grep -q 'install ok installed'" || fail "ellekit is not installed. Both tweaks depend on it."
fi

install_tweak eggupdate eggupdate.dylib EGGUPDATE_ARMED=1
install_tweak uinav egiuinav.dylib

step "eggupdate loads in the App Store"
before=$(armed_count)
dev "killall -9 AppStore 2>/dev/null || true"
dev "uiopen --bundleid com.apple.AppStore"
sleep 8
after=$(armed_count)
dev "tail -n 3 $log 2>/dev/null || true"
dev "killall -9 AppStore 2>/dev/null || true"
[ "$after" -gt "$before" ] || fail "eggupdate did not log a trigger watch. Unlock the phone and run this again."

step "respring"
dev "killall -9 SpringBoard"
sleep 15

step "egiuinav answers"
dev "rm -f /tmp/egi-uinav.done; printf %s state > /tmp/egi-uinav.cmd"
answered=0
for _ in 1 2 3 4 5 6; do
  sleep 1
  if dev "test -f /tmp/egi-uinav.done"; then
    answered=1
    break
  fi
done
[ "$answered" -eq 1 ] || fail "egiuinav did not answer the state command. Unlock the phone and run this again."
dev "cat /tmp/egi-uinav.done"
echo

echo "done. Unlock the phone, keep Auto-Lock on Never with no passcode, then press Check store."
