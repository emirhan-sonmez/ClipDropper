// swift-tools-version:6.0
import PackageDescription

#if os(Linux)
let packageDependencies: [Package.Dependency] = [
    .package(url: "https://github.com/apple/swift-crypto.git", "3.0.0"..<"5.0.0")
]
let kitDependencies: [Target.Dependency] = [
    .product(name: "Crypto", package: "swift-crypto")
]
#else
let packageDependencies: [Package.Dependency] = []
let kitDependencies: [Target.Dependency] = []
#endif

let package = Package(
    name: "ClipKit",
    platforms: [.iOS(.v17), .macOS(.v14)],
    products: [
        .library(name: "ClipKit", targets: ["ClipKit"])
    ],
    dependencies: packageDependencies,
    targets: [
        .target(
            name: "ClipKit",
            dependencies: kitDependencies,
            swiftSettings: [.swiftLanguageMode(.v6)]
        ),
        .testTarget(
            name: "ClipKitTests",
            dependencies: ["ClipKit"],
            swiftSettings: [.swiftLanguageMode(.v6)]
        )
    ]
)
