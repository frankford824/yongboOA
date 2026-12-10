// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "YongboCore",
    platforms: [
        .macOS(.v26)
    ],
    products: [
        .library(
            name: "YongboCore",
            targets: ["YongboCore"]
        )
    ],
    targets: [
        .target(
            name: "YongboCore",
            swiftSettings: [
                .swiftLanguageMode(.v6)
            ]
        ),
        .testTarget(
            name: "YongboCoreTests",
            dependencies: ["YongboCore"],
            swiftSettings: [
                .swiftLanguageMode(.v6)
            ]
        )
    ]
)
