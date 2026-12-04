// swift-tools-version:5.9
//
// The simulation on its own, as a command-line tool: no window, no Metal. It exists so the game's
// rules can be run, timed and checked without launching the app (see Tools/SimDump).
//
//   swift run -c release SimDump deathmatch 3000

import PackageDescription

let package = Package(
    name: "ThePitSim",
    platforms: [.macOS(.v14)],
    targets: [
        .executableTarget(
            name: "SimDump",
            path: ".",
            // (Everything else is the app's, and is built by Xcode: see project.yml.)
            exclude: [
                "ThePit/App", "ThePit/Audio", "ThePit/Game", "ThePit/Input", "ThePit/Render", "ThePit/UI",
                "ThePit.xcodeproj", "Tools/parity", "project.yml", "README.md",
            ],
            sources: ["ThePit/Sim", "Tools/SimDump"]
        )
    ]
)
