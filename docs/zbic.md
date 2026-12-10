# MeloNX ZBIC

The Swift iOS target links and embeds the ARM64 Native AOT build of `Ryujinx.Headless.SDL2`. The loader uses LibHac's NSO header layout and storage interface, with a decoder selected per section. A compressed section uses ZBIC when NSO flag 7 is set. A ZBIC frame must have the correct magic and consume the section's complete stored length. LZ4 sections and raw sections use their own paths. All sections must fit the file and image, and decoded sections must match the exact size and any SHA-256 digest specified by the header. The loader reads the original storage without modifying it.

The iOS build statically links the ZBIC decoder into Ryujinx. Local macOS and Linux .NET builds produce a host library with the platform C compiler. Windows and cross-compiled desktop builds require a matching native decoder library to load ZBIC sections. Legacy NSO formats work without this library. See [codec sources and licenses](../distribution/native/zbic/README.md).

Run the synthetic loader tests with .NET 8 on macOS or Linux:

```sh
dotnet test src/Ryujinx.Tests/Ryujinx.Tests.csproj -c Release --filter FullyQualifiedName~NsoExecutableTests
```

The **iOS unsigned IPA** workflow builds from source on a macOS 26 runner and uploads `MeloNX-ZBIC-unsigned.ipa` and the signing entitlements. Packaging verifies that the embedded Ryujinx dylib matches the Native AOT publish output byte for byte. For a local build, pull the Git LFS dependencies, use Xcode 26 with its iOS components, and build the `MeloNX` scheme for a generic iOS device with signing off. Run `bash distribution/ios/package-ipa.sh <path-to-MeloNX.app> <output-dir>` from the repository.

MeloNX ZBIC uses `com.ishy41.MeloNX-ZBIC` and the `melonx-zbic://` deep link scheme. The IPA needs a compatible signing and provisioning profile before it can install on an iPhone. The included entitlement file carries the existing increased memory and Wi-Fi Aware settings, subject to the profile. The Xcode Archive configuration retains the extended virtual addressing entitlement. The StikDebug hook uses the installed bundle ID. Feather signing and on-device JIT behavior depend on the actual signing setup and iOS version.

EA Sports FC 27 (`0100C49025D3E000`) was not used for the codec tests. ZBIC support addresses the executable-loading failure. The game's runtime compatibility is unverified. Eden has separate reports and fixes around [Maxwell PRMT](https://git.eden-emu.dev/eden-emu/eden/pulls/4879) and [texture writeback](https://git.eden-emu.dev/eden-emu/eden/pulls/4878). This Ryujinx fork still logs unimplemented PRMT variants. [Ryubing issue #493](https://github.com/Ryubing/Issues/issues/493) reports a separate SDK 22.2.0 startup failure in another title. It would take an on-device log to determine whether any of these issues also block FC 27 here.
