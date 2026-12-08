// Estructuras del modelo cinético del hepatocito y su carga desde JSON (data/hepatocyte.json).
#pragma once

#include <cmath>
#include <limits>
#include <map>
#include <string>
#include <vector>

#include "cell/json.hpp"

namespace cell {

// Constantes físicas (SI salvo indicación)
namespace phys {
constexpr double R = 8.314462618;        // J/(mol·K)
constexpr double F = 96485.33212;        // C/mol
constexpr double kJ = 1000.0;
}  // namespace phys

struct Compartment {
    std::string id, name;
    double volume = 1.0;   // relativo al citosol (las velocidades se expresan por litro de citosol)
    bool boundary = false; // sangre sinusoidal: concentraciones fijadas por el escenario
};

enum class SpeciesKind { Metabolite, Signal, Potential };

struct Species {
    std::string id, name, formula, compartmentId, unit = "mM";
    int compartment = -1;
    double initial = 0.0;
    bool fixed = false;        // condición de frontera (no evoluciona)
    bool currency = false;     // cofactor (ATP, NAD…): se dibuja aparte en los diagramas
    bool polymer = false;      // polímero (glucógeno): actividad constante, no entra en Q ni en K'eq
    SpeciesKind kind = SpeciesKind::Metabolite;
};

struct Term {
    int species = -1;
    double stoich = 1.0;
    double K = 0.1;     // constante de semisaturación (mM)
    double hill = 1.0;  // cooperatividad del sustrato
};

// Efecto alostérico: x es una concentración o un cociente de dos especies.
struct Modifier {
    enum class Kind { Activator, Inhibitor } kind = Kind::Inhibitor;
    int species = -1;
    int ratioDen = -1;    // si >= 0, x = c[species]/c[ratioDen]
    int relief = -1;      // especie que alivia al inhibidor (p. ej. F1P sobre GKRP)
    double reliefK = 1.0;
    double K = 1.0, n = 1.0, basal = 0.0;
    std::string label;
};

// Control por una señal (fosforilación por PKA, AMPK, inducción génica…), s ∈ [0,1].
struct SignalControl {
    std::string signal;
    int index = -1;
    bool activeWhenHigh = true;  // "on": activa con la señal; "off": la señal la inactiva
    double weight = 1.0;
};

enum class RateLaw { Modular, Leak };

struct Reaction {
    std::string id, name, enzyme, gene, ec, equation, ref, notes;
    std::vector<std::string> pathways;
    std::vector<Term> substrates, products;
    bool reversible = true;
    RateLaw law = RateLaw::Modular;
    double vmax = 0.0;             // mM/s (por litro de citosol)
    double dG0 = std::numeric_limits<double>::quiet_NaN();  // kJ/mol, ΔG°' (pH 7, 25–37 °C)
    double keq = std::numeric_limits<double>::quiet_NaN();  // adimensional en unidades mM
    bool keqEstimated = false;
    double z = 0.0;     // carga positiva neta llevada de la matriz al espacio intermembrana
    double nH = 0.0;    // protones llevados de la matriz al espacio intermembrana
    std::vector<Modifier> modifiers;
    std::vector<SignalControl> signals;
    std::string scaleParam;  // parámetro global que multiplica la velocidad
    int scaleIndex = -1;
};

struct Parameter {
    std::string id, name, unit, description;
    double value = 0.0, min = 0.0, max = 1.0;
    bool logScale = false;
};

struct Pathway {
    std::string id, name, chapter, organelle, color, description;
    std::vector<std::string> reactions;  // ids
    Json layout;                         // {"especie":[x,y], ...}
};

struct Scenario {
    std::string id, name, description;
    std::vector<std::pair<std::string, double>> species;     // concentraciones fijadas / iniciales
    std::vector<std::pair<std::string, double>> parameters;
    std::vector<std::pair<std::string, double>> enzymes;     // factores de actividad (deficiencias)
};

// Señales algebraicas que calcula el módulo de señalización
enum SignalId {
    SIG_INSULIN = 0,   // ocupación del receptor de insulina
    SIG_GLUCAGON,      // ocupación del receptor de glucagón
    SIG_PKA,           // actividad de PKA (por AMPc)
    SIG_PHOSPHO,       // fracción fosforilada de las dianas de PKA (estado)
    SIG_AMPK,          // actividad de AMPK (por AMP/ATP)
    SIG_PDH,           // fracción activa (desfosforilada) del complejo PDH
    SIG_GNG_GENE,      // programa transcripcional de ayuno (CREB/FOXO1, PGC-1α)
    SIG_LIPO_GENE,     // programa lipogénico (SREBP-1c / ChREBP)
    SIG_COUNT
};

class Model {
public:
    std::string name, version, description;
    double temperature = 310.15;  // K
    double deltaPH = 0.5;         // pH matriz − pH citosol
    double membraneCapacitance = 6.75e-3;  // mM/mV (capacidad efectiva, Beard 2005)

    std::vector<Compartment> compartments;
    std::vector<Species> species;
    std::vector<Reaction> reactions;
    std::vector<Parameter> parameters;
    std::vector<Pathway> pathways;
    std::vector<Scenario> scenarios;
    Json raw;  // documento original (descripciones de orgánulos, observables…)

    // Índices de especies de señalización/estado especiales
    int idxCamp = -1, idxPhospho = -1, idxGngGene = -1, idxLipoGene = -1, idxDpsi = -1;

    static Model load(const std::string& path);
    static Model fromJson(const Json& doc);

    int speciesIndex(const std::string& id) const;
    int reactionIndex(const std::string& id) const;
    int parameterIndex(const std::string& id) const;
    int compartmentIndex(const std::string& id) const;
    const Scenario* scenario(const std::string& id) const;

    static const char* signalName(int s);
    static int signalIndex(const std::string& name);

    double RT() const { return phys::R * temperature; }  // J/mol

private:
    std::map<std::string, int> speciesMap_, reactionMap_, parameterMap_, compartmentMap_;
    void buildIndex();
    void parseEquation(Reaction& r, const Json& km, const Json& hill);
};

}  // namespace cell
