import CryptoKit
import Foundation
import Testing
@testable import YongboCore

@Suite("UpdateVerifier Ed25519 验签、SemVer 与强更判定")
struct UpdateVerifierTests {
    @Test("Ed25519 签名验证通过与篡改拒绝")
    func ed25519ManifestSignatureVerification() throws {
        let priv = Curve25519.Signing.PrivateKey()
        let pubBase64 = priv.publicKey.rawRepresentation.base64EncodedString()

        let manifestJSON = """
        {
          "version": "1.0.4",
          "build": 5,
          "file": "YongboOA-1.0.4-mac-arm64.zip",
          "size": 12345,
          "sha256": "deadbeef",
          "notes": ["修复对账细节", "优化缓存命中率"],
          "forceUpdate": false,
          "minSupportedBuild": 4,
          "minSupportedVersion": "1.0.3"
        }
        """
        let data = Data(manifestJSON.utf8)
        let sig = try priv.signature(for: data).base64EncodedString()

        let decoded = try UpdateVerifier.verifyAndDecodeManifest(
            manifestData: data,
            signatureBase64: sig,
            publicKeyBase64: pubBase64
        )
        #expect(decoded.version == "1.0.4")
        #expect(decoded.build == 5)

        let tampered = Data(manifestJSON.replacingOccurrences(of: "1.0.4", with: "9.9.9").utf8)
        #expect(throws: UpdateVerifyError.badSignature) {
            _ = try UpdateVerifier.verifyAndDecodeManifest(
                manifestData: tampered,
                signatureBase64: sig,
                publicKeyBase64: pubBase64
            )
        }
    }

    @Test("SemVer、minSupportedBuild 与 minSupportedVersion 强制更新判定")
    func semVerAndForceUpdateEvaluation() {
        #expect(UpdateVerifier.compareSemVer("1.0.10", "1.0.3") > 0)
        #expect(UpdateVerifier.compareSemVer("v1.0.3", "1.0.3") == 0)
        #expect(UpdateVerifier.compareSemVer("1.0.2", "1.0.3") < 0)

        let optionalManifest = UpdateManifest(version: "1.0.4", build: 5, file: "a.zip", size: 10, sha256: "00")
        let d1 = UpdateVerifier.evaluate(manifest: optionalManifest, currentVersion: "1.0.3", currentBuild: 4)
        #expect(d1 == .optionalUpdate(optionalManifest))

        let forcedByMinVer = UpdateManifest(
            version: "1.1.0",
            build: 10,
            file: "b.zip",
            size: 10,
            sha256: "00",
            minSupportedVersion: "1.0.5"
        )
        if case .forcedUpdate(let m, let reason) = UpdateVerifier.evaluate(manifest: forcedByMinVer, currentVersion: "1.0.3", currentBuild: 4) {
            #expect(m.version == "1.1.0")
            #expect(reason.contains("1.0.5"))
        } else {
            Issue.record("应当触发 minSupportedVersion 强制更新")
        }

        let sameVer = UpdateManifest(version: "1.0.3", build: 4, file: "c.zip", size: 10, sha256: "00")
        #expect(UpdateVerifier.evaluate(manifest: sameVer, currentVersion: "1.0.3", currentBuild: 4) == .upToDate)
    }

    @Test("SHA-256 流式校验识别正确文件与损坏文件")
    func packageSha256Verification() throws {
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("yongbo-pkg-\(UUID().uuidString).bin")
        defer { try? FileManager.default.removeItem(at: tmp) }

        let payload = Data("YONGBO-MAC-OTA-PAYLOAD-v1.0.4".utf8)
        try payload.write(to: tmp)
        let sha = SHA256.hash(data: payload).map { String(format: "%02x", $0) }.joined()

        try UpdateVerifier.verifyPackageFile(at: tmp, expectedSize: Int64(payload.count), expectedSha256: sha)

        #expect(throws: UpdateVerifyError.self) {
            try UpdateVerifier.verifyPackageFile(at: tmp, expectedSize: Int64(payload.count), expectedSha256: "0000")
        }
    }
}
