# Install IntoChat OS
Role: Operator
Shipped: true
Operations: open, probe-hardware, select-disk, generate-recovery-kit, acknowledge-recovery-kit, set-custody-options, flash-and-seal

Guided 3-step bare-metal PCIe NVMe installer (`app.installer`) flashing the 4-partition GPT Sovereign OS layout,
enrolling UEFI Secure Boot keys with Option ROM video safety, and sealing `INTOCHAT-STATE` (`LUKS2` `aes-xts-plain64`)
to `/dev/tpmrm0` PCR 7 + signed PCR 11 with a zero-cloud 24-word Split-Knowledge Emergency Recovery Kit.
