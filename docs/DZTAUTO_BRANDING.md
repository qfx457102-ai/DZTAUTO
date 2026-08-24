# DZTAUTO branding

The production host application is branded as **DZTAUTO**.

- App display name: `DZTAUTO`
- Host bundle identifier: `com.dztauto.app`
- ReplayKit extension display name: `DZTAUTO Broadcast`
- ReplayKit extension bundle identifier: `com.dztauto.app.broadcast`
- Primary URL scheme: `dztauto://`
- Compatibility URL scheme: `wdavideo://`
- Unsigned IPA artifact: `DZTAUTO-unsigned.ipa`
- App icon asset catalog: `HostApp/Assets.xcassets/AppIcon.appiconset`

For production signing, replace the bundle identifiers with identifiers owned by the signing Apple Developer team if necessary. Keep the host and extension identifiers synchronized with `BroadcastViewController.swift` and the Windows client `HostBundleId`.
