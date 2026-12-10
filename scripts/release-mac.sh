#!/bin/zsh
set -euo pipefail

# 永箔工作台 macOS Release 构建、签名、公证、DMG 打包与清单生成脚本
# 用法：./scripts/release-mac.sh [version] [build]
# 可选环境变量：
#   SIGNING_IDENTITY="Developer ID Application: ..."
#   NOTARY_PROFILE="yongbo-notary"

VERSION="${1:-1.0.3}"
BUILD="${2:-4}"
ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
DIST_DIR="${ROOT_DIR}/dist/mac"
ARCHIVE_PATH="${DIST_DIR}/YongboOA.xcarchive"
APP_PATH="${DIST_DIR}/YongboOA.app"
ZIP_NAME="YongboOA-${VERSION}-mac-arm64.zip"
DMG_NAME="YongboOA-${VERSION}-mac-arm64.dmg"

export DEVELOPER_DIR="/Applications/Xcode.app/Contents/Developer"

mkdir -p "${DIST_DIR}"
rm -rf "${ARCHIVE_PATH}" "${APP_PATH}" "${DIST_DIR}/${ZIP_NAME}" "${DIST_DIR}/${DMG_NAME}"

echo "==> [1/5] 运行全量 YongboCore Swift Testing 单元测试..."
(cd "${ROOT_DIR}/Packages/YongboCore" && swift test)

echo "==> [2/5] 编译并归档 YongboOA Release v${VERSION} (build ${BUILD})..."
xcodebuild \
  -project "${ROOT_DIR}/YongboOA.xcodeproj" \
  -scheme YongboOA \
  -configuration Release \
  -archivePath "${ARCHIVE_PATH}" \
  MARKETING_VERSION="${VERSION}" \
  CURRENT_PROJECT_VERSION="${BUILD}" \
  archive

cp -R "${ARCHIVE_PATH}/Products/Applications/YongboOA.app" "${APP_PATH}"

if [[ -n "${SIGNING_IDENTITY:-}" ]]; then
  echo "==> [3/5] 使用 Developer ID 进行 Hardened Runtime 签名..."
  codesign --force --deep --options runtime --timestamp --sign "${SIGNING_IDENTITY}" "${APP_PATH}"
  codesign --verify --deep --strict --verbose=2 "${APP_PATH}"
else
  echo "==> [3/5] 未配置 SIGNING_IDENTITY，使用本地 Ad-hoc 签名..."
  codesign --force --deep --sign - "${APP_PATH}"
fi

echo "==> [4/5] 打包 OTA ZIP 与精装 DMG..."
ditto -c -k --sequesterRsrc --keepParent "${APP_PATH}" "${DIST_DIR}/${ZIP_NAME}"
hdiutil create -volname "永箔工作台 ${VERSION}" -srcfolder "${APP_PATH}" -ov -format UDZO "${DIST_DIR}/${DMG_NAME}"

if [[ -n "${NOTARY_PROFILE:-}" && -n "${SIGNING_IDENTITY:-}" ]]; then
  echo "==> [4.5/5] 提交 Apple Notarization 公证并装订票据..."
  xcrun notarytool submit "${DIST_DIR}/${DMG_NAME}" --keychain-profile "${NOTARY_PROFILE}" --wait
  xcrun stapler staple "${DIST_DIR}/${DMG_NAME}"
fi

ZIP_SHA256="$(shasum -a 256 "${DIST_DIR}/${ZIP_NAME}" | awk '{print $1}')"
ZIP_SIZE="$(stat -f%z "${DIST_DIR}/${ZIP_NAME}")"
PUBLISHED_AT="$(date -u +"%Y-%m-%dT%H:%M:%SZ")"

cat > "${DIST_DIR}/releases.mac.json" <<EOF
{
  "version": "${VERSION}",
  "build": ${BUILD},
  "minimumSystem": "26.0",
  "arch": "arm64",
  "file": "${ZIP_NAME}",
  "size": ${ZIP_SIZE},
  "sha256": "${ZIP_SHA256}",
  "notes": [
    "永箔工作台 macOS 原生客户端 v${VERSION} (build ${BUILD})",
    "完整同步 origin/windows 6023fe7 四域工作台、App Grants、Finder 资产工作台与分级通知中心"
  ],
  "publishedAt": "${PUBLISHED_AT}",
  "forceUpdate": false,
  "minSupportedBuild": ${BUILD},
  "minSupportedVersion": "${VERSION}"
}
EOF

echo "==> [5/5] 产物已输出至 ${DIST_DIR}："
ls -lh "${DIST_DIR}/${ZIP_NAME}" "${DIST_DIR}/${DMG_NAME}" "${DIST_DIR}/releases.mac.json"
