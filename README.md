# VMM7100 DSC fix

Brings back missing DSC (4K high refresh rate) on DisplayPort to HDMI 2.1 adapters built on the
Synaptics **VMM7100** chip, without unplugging anything.

A small Windows program checks the adapter when you sign in. If the adapter is wrongly hiding DSC
support, the program restarts the adapter's chip. It does not change the adapter's firmware.

| Tested with | |
|---|---|
| Adapter | Cable Matters 102101 (VMM7100 rev A1) |
| Adapter firmware | `Spyder_fw_DP_CM` 7.02.126 |
| GPU | NVIDIA RTX 5090, driver 617.42 |
| Display | LG TV, 3840x2160 at 164 Hz |
| OS | Windows 11, build 26200 |

This is the only setup it has been tested on. It needs an NVIDIA GPU.

## Issue

After a cold boot, and sometimes after a restart, the display comes up without DSC. High refresh rate
modes that need DSC are then missing or unusable.

- Restarting the display device in Windows (for example with `pnputil`) does not help.
- Unplugging the adapter **at the GPU end** and plugging it back in does.
- It does not happen on every boot, so it looks random.

### How to tell if you have this problem

Run `Check status.bat` while DSC is missing. It only reads from the adapter and never resets it.

| | DSC cap | FEC cap | DSC enable |
|---|---|---|---|
| Healthy | `0x03` | `0xFF` | `0x01` |
| This bug | `0x00` and/or | `0x00` | `0x00` |

If both capabilities look healthy while DSC is missing, you have a different problem and this tool
will not fix it.

## Cause

The adapter's firmware has a bug: a single badly timed question from the GPU makes it stop offering
DSC until its chip restarts.

### What should happen

Before using DSC, the GPU reads two values from the adapter over the DisplayPort AUX channel:

| DPCD address | Meaning | Correct value |
|---|---|---|
| `0x60` | DSC capability | `0x03` |
| `0x90` | FEC capability (error correction that DisplayPort needs for DSC) | `0xFF` |

The GPU also writes its vendor ID (OUI) to DPCD `0x300`-`0x302`, so the adapter knows what it is
connected to. For NVIDIA that is `00-04-4B`.

### What goes wrong

The firmware hides DSC and FEC from sources it has not identified yet. Instead of answering "no" just
for now, it **clears its own enable bit**. In simplified form:

```c
// DPCD read handler, 0x80024DA2
if (address >= 0x60 && address <= 0x6F && (config[0x230] & 2)) {   // DSC, 0x8002504A
    if (source_unknown && (config[0x258] & 1)) {
        config[0x230] &= ~2;        // never set again
        return 0;
    }
}
if (address == 0x90 && (config[0x230] & 4)) {                      // FEC, 0x80025154
    if (source_unknown && (config[0x258] & 1)) {
        config[0x230] &= ~4;        // never set again
        return 0;
    }
}
```

If anything reads `0x60` or `0x90` before the vendor ID is written, that capability reads as 0 from then
on, even after the NVIDIA driver identifies itself. Nothing found in the firmware's normal operation
sets the bits again. Only a chip restart reloads them.

The two bits are independent, so one read can hide FEC while DSC still looks fine. The result is the
same, because DSC cannot be used without FEC.

### Why it behaves the way it does

- **It looks random** because it depends on what is read first while the PC starts.
- **Cold boots are the main trigger** because the adapter has lost power and forgotten the GPU. If it
  keeps power through a restart, it still remembers the GPU and the bug cannot newly trigger.
- **Restarting the driver does not help** because the wrong answer is stored in the adapter, not in
  Windows.
- **Replugging at the GPU end helps** because it restarts the adapter's chip.

### Evidence

Captured on a real boot after a shutdown, with the NVIDIA driver loaded and the link trained:

| | DSC cap `0x60` | FEC cap `0x90` | DSC enable `0x160` |
|---|---|---|---|
| Before the chip reset | `0x03` | **`0x00`** | `0x00` |
| About 4 seconds after it | `0x03` | `0xFF` | `0x01` |

Nothing was replugged and the firmware was not changed.

**What is not proven:**

- What makes the early read. It is probably the GPU's boot firmware, before Windows loads, but that has
  not been captured.
- The DSC (`0x60`) half has been found in the code, but only the FEC (`0x90`) half has been seen
  failing live.

### The proper fix

This needs a firmware update from the adapter maker or Synaptics. While the source is unknown, the
firmware should return 0 **without** clearing the bits in `config[0x230]`, then report the real
capabilities once the vendor ID has been written.

## Workaround

`DscReset.exe` restarts the adapter's chip over the DisplayPort cable. This has the same effect as
replugging it.

### Install

1. Download this repository and put the folder somewhere permanent. The startup task points to it.
2. Run `Install at startup.bat`. It builds the program with the C# compiler included in Windows, then
   adds a scheduled task that needs administrator rights.
3. Shut down, start the PC and sign in. Then check `reset.log`.

The task runs 10 seconds after sign-in. On a good boot it does nothing. On a bad boot the screen goes
black for a few seconds and DSC comes back. If it cannot tell which it is, it resets.

It only runs at sign-in. If DSC disappears later, for example after sleep, use `Reset now.bat`.

### Files

| File | What it does |
|---|---|
| `Install at startup.bat` | Builds the program if needed and adds the startup task |
| `Remove from startup.bat` | Removes the startup task |
| `Reset now.bat` | Resets the adapter now, even if DSC is working |
| `Check status.bat` | Shows the current state without resetting |
| `Build.bat` | Rebuilds `DscReset.exe` |
| `DscReset.cs` | Source code |
| `Setup.ps1` | Creates or removes the scheduled task |

`DscReset.exe` can also be run directly. It has no window and writes its results to `reset.log`.

| Option | Action |
|---|---|
| none | Always reset |
| `--if-needed` | Reset only if DSC or FEC is hidden (used by the startup task) |
| `--status` | Report only |

| Exit code | Meaning |
|---|---|
| 0 | Success, or no reset needed |
| 1 | Failed, see `reset.log` |
| 2 | Unknown option |
| 3 | Reset done, but DSC is still missing or could not be checked |

### How it works

1. Finds the adapter through NVIDIA's NVAPI by its Synaptics branch ID (`90-CC-24`). It stops if it
   finds more than one.
2. Waits for the link to be trained before reading `0x60` and `0x90`, so its own check cannot trigger
   the bug.
3. Checks that the chip is running its normal firmware.
4. Writes `0xF5` to register `0x2020021C` through the adapter's command mailbox (DPCD `0x4B2`-`0x4C3`).
   The firmware treats this as "restart the chip". It is the same request as the "Reset board" button
   in Synaptics' VmmDPTool64.
5. Confirms that the chip really restarted, then reads the capabilities again.

### Safety and limits

- It has no code to read, erase or write the adapter's flash.
- **Do not reset the adapter after a failed firmware update.** A restart makes the chip load whatever
  is in flash. Get a verified flash first.
- It will not run while VmmDPTool64 is open, so it cannot interrupt a firmware update.
- It recognises Synaptics adapters in general, not the VMM7100 specifically. The register address was
  only checked on the VMM7100, so do not use it with other Synaptics hubs or adapters.
- It relies on the AUX channel function in NVIDIA's NVAPI, so a driver update could break it.
- It was developed with UAC turned off. If `Reset now.bat` or `Check status.bat` fails on your PC, try
  running it as administrator.

This is an unofficial project. It is not affiliated with Synaptics, Cable Matters or NVIDIA, and it
contains none of their firmware or software. Use it at your own risk.

Released under the [MIT License](LICENSE).
