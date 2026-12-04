// What Synth.swift takes from the simulation, and all it takes: a point in the world, and the
// two weapons' numbers. (They are written out again here so that the Synth can be compiled by
// itself; the real ones are in apple/ThePit/Sim.)

struct Vec3 {
    var x = 0.0
    var y = 0.0
    var z = 0.0
}

let W_BLAST = 0
let W_PULSE = 1
