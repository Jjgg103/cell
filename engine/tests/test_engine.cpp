// Pruebas del motor: JSON, carga del modelo, conservación de restos (moieties),
// segunda ley de la termodinámica, API C y comportamiento fisiológico por escenarios.
#include <cmath>
#include <cstdio>
#include <functional>
#include <string>
#include <vector>

#include "cell/cell_api.h"
#include "cell/simulator.hpp"

using namespace cell;

static int g_failures = 0, g_checks = 0;

#define CHECK(cond, ...)                                                   \
    do {                                                                   \
        ++g_checks;                                                        \
        if (!(cond)) {                                                     \
            ++g_failures;                                                  \
            std::printf("  FALLO %s:%d: %s — ", __FILE__, __LINE__, #cond); \
            std::printf(__VA_ARGS__);                                      \
            std::printf("\n");                                             \
        }                                                                  \
    } while (0)

static double obs(Simulator& sim, const std::string& id) {
    std::vector<double> o;
    sim.observables(o);
    for (size_t i = 0; i < o.size(); ++i)
        if (sim.observableInfo()[i].id == id) return o[i];
    return std::nan("");
}

static double conc(const Simulator& sim, const std::string& id) {
    return sim.concentrations()[sim.model().speciesIndex(id)];
}

// Cantidad total de un resto conservado (Σ c·V)
static double pool(const Simulator& sim, const std::vector<std::pair<std::string, double>>& members) {
    double total = 0;
    for (auto& m : members) {
        int i = sim.model().speciesIndex(m.first);
        total += m.second * sim.concentrations()[i] * sim.model().compartments[sim.model().species[i].compartment].volume;
    }
    return total;
}

static void testJson() {
    std::puts("JSON");
    Json j = Json::parse(R"({"a": [1, 2.5, "xé"], "b": {"c": true, "d": null}, /* comentario */ "e": -3e-2})");
    CHECK(j["a"].size() == 3, "tamaño");
    CHECK(j["a"][1].number() == 2.5, "número");
    CHECK(j["a"][2].string() == "x\xc3\xa9", "unicode");
    CHECK(j["b"]["c"].boolean(), "booleano");
    CHECK(j["b"]["d"].isNull(), "null");
    CHECK(std::fabs(j["e"].number() + 0.03) < 1e-15, "exponente");
    Json r = Json::parse(j.dump());
    CHECK(r.dump() == j.dump(), "ida y vuelta");
    bool threw = false;
    try { Json::parse("{\"a\": }"); } catch (const JsonError&) { threw = true; }
    CHECK(threw, "error de sintaxis");
}

static void testConservation(Simulator& sim) {
    std::puts("Conservación de restos");
    const std::vector<std::pair<std::string, std::vector<std::pair<std::string, double>>>> pools = {
        {"adenilatos citosólicos", {{"atp_c", 1}, {"adp_c", 1}, {"amp_c", 1}}},
        {"adenilatos mitocondriales", {{"atp_m", 1}, {"adp_m", 1}}},
        {"uridina", {{"utp_c", 1}, {"udp_c", 1}, {"udpg", 1}}},
        {"NAD citosólico", {{"nad_c", 1}, {"nadh_c", 1}}},
        {"NAD mitocondrial", {{"nad_m", 1}, {"nadh_m", 1}}},
        {"NADP", {{"nadp_c", 1}, {"nadph_c", 1}}},
        {"ubiquinona", {{"q", 1}, {"qh2", 1}}},
        {"biopterina", {{"bh4", 1}, {"bh2", 1}}},
        {"CoA citosólica", {{"coa_c", 1}, {"accoa_c", 1}, {"malcoa", 1}, {"palmcoa_c", 1}, {"acacoa_c", 1}, {"hmgcoa_c", 1}}},
        {"CoA mitocondrial", {{"coa_m", 1}, {"accoa_m", 1}, {"succoa", 1}, {"palmcoa_m", 1}, {"acacoa_m", 1}, {"hmgcoa_m", 1}, {"ivcoa", 1}}},
        {"ornitina", {{"orn_c", 1}, {"citr_c", 1}, {"argsuc", 1}, {"arg_c", 1}, {"orn_m", 1}, {"citr_m", 1}}},
    };
    std::vector<double> before;
    for (auto& p : pools) before.push_back(pool(sim, p.second));
    int steps = sim.advance(3600);
    CHECK(steps > 0, "la integración falló: %s", sim.lastError().c_str());
    for (size_t k = 0; k < pools.size(); ++k) {
        double after = pool(sim, pools[k].second);
        double rel = std::fabs(after - before[k]) / std::max(before[k], 1e-12);
        CHECK(rel < 1e-5, "%s: %.6g → %.6g (error relativo %.2e)", pools[k].first.c_str(), before[k], after, rel);
    }
}

static void testSecondLaw(Simulator& sim) {
    std::puts("Segunda ley (v·ΔG ≤ 0 en reacciones reversibles)");
    std::vector<double> v, dg;
    sim.fluxes(v);
    sim.deltaG(dg);
    for (size_t k = 0; k < v.size(); ++k) {
        const Reaction& r = sim.model().reactions[k];
        if (!r.reversible || !std::isfinite(dg[k])) continue;
        if (std::fabs(v[k]) < 1e-9 || std::fabs(dg[k]) < 1e-6) continue;
        CHECK(v[k] * dg[k] < 0, "%s: v = %.3g mM/s, ΔG = %.3g kJ/mol", r.id.c_str(), v[k], dg[k]);
    }
}

static void testCApi() {
    std::puts("API C");
    cell_handle h = cell_create(CELL_MODEL_PATH);
    CHECK(h != nullptr, "cell_create: %s", cell_last_error());
    if (!h) return;
    std::string d = cell_describe(h);
    Json desc = Json::parse(d);
    CHECK(desc["species"].size() == size_t(cell_species_count(h)), "describe/especies");
    CHECK(desc["reactions"].size() == size_t(cell_reaction_count(h)), "describe/reacciones");
    CHECK(cell_apply_scenario(h, "alimentado") == 1, "escenario");
    CHECK(cell_apply_scenario(h, "no_existe") == 0, "escenario inexistente");
    CHECK(cell_set_parameter(h, "insulin", 300) == 1, "parámetro");
    CHECK(cell_set_enzyme_factor(h, "ALDOB", 0.5) == 1, "factor por gen");
    CHECK(cell_advance(h, 60, 100000) > 0, "advance: %s", cell_last_error());
    std::vector<double> v(cell_reaction_count(h));
    CHECK(cell_get_fluxes(h, v.data(), int(v.size())) == int(v.size()), "flujos");
    for (double x : v) CHECK(std::isfinite(x), "flujo no finito");
    cell_destroy(h);
}

struct Physiology {
    std::string scenario;
    double hours;
    std::function<void(Simulator&)> check;
};

static void testPhysiology(const Model& model) {
    std::puts("Fisiología por escenarios");
    std::vector<Physiology> cases = {
        {"alimentado", 2.0, [](Simulator& s) {
             CHECK(obs(s, "glucose_output") < 0, "el hígado alimentado debe captar glucosa (%.3g)", obs(s, "glucose_output"));
             CHECK(obs(s, "glycogen") > 250, "debe acumular glucógeno (%.1f mM)", obs(s, "glycogen"));
             CHECK(obs(s, "lipogenesis") > 0, "lipogénesis activa");
         }},
        {"postabsortivo", 2.0, [](Simulator& s) {
             CHECK(obs(s, "glucose_output") > 0, "debe liberar glucosa (%.3g)", obs(s, "glucose_output"));
             CHECK(obs(s, "atp_adp_c") > 2, "ATP/ADP citosólico (%.2f)", obs(s, "atp_adp_c"));
             CHECK(obs(s, "dpsi") > 120 && obs(s, "dpsi") < 200, "ΔΨm fisiológico (%.1f mV)", obs(s, "dpsi"));
             double po = obs(s, "p_o_ratio");
             CHECK(po > 1.5 && po < 2.6, "P/O (%.2f)", po);
         }},
        {"ayuno", 4.0, [](Simulator& s) {
             CHECK(obs(s, "glucose_output") > 0, "gluconeogénesis neta (%.3g)", obs(s, "glucose_output"));
             CHECK(obs(s, "gluconeogenesis") > 0, "FBPasa > PFK (%.3g)", obs(s, "gluconeogenesis"));
             CHECK(obs(s, "ketone_output") > 0.3, "cetogénesis (%.3g µmol/g/min)", obs(s, "ketone_output"));
             CHECK(obs(s, "lactate_uptake") > 0, "captación de lactato (%.3g)", obs(s, "lactate_uptake"));
         }},
        {"etanol", 1.0, [](Simulator& s) {
             CHECK(obs(s, "ethanol_oxidation") > 0.5, "oxidación de etanol (%.3g)", obs(s, "ethanol_oxidation"));
             CHECK(obs(s, "lactate_pyruvate") > 20, "lactato/piruvato elevado (%.3g)", obs(s, "lactate_pyruvate"));
         }},
        {"desacoplante", 0.5, [](Simulator& s) {
             CHECK(obs(s, "dpsi") < 150, "ΔΨm cae con desacoplante (%.1f)", obs(s, "dpsi"));
             CHECK(obs(s, "p_o_ratio") < 1.5, "P/O cae (%.2f)", obs(s, "p_o_ratio"));
         }},
        {"hipoxia", 0.5, [](Simulator& s) {
             CHECK(obs(s, "nadh_nad_m") > 0.3, "NADH mitocondrial alto (%.3g; referencia ≈ 0,13)", obs(s, "nadh_nad_m"));
             CHECK(obs(s, "lactate_uptake") < 0, "el hígado hipóxico exporta lactato (%.3g)", obs(s, "lactate_uptake"));
             CHECK(obs(s, "atp_adp_c") < 2, "cae la carga energética (%.2f)", obs(s, "atp_adp_c"));
         }},
        {"von_gierke", 2.0, [](Simulator& s) {
             CHECK(obs(s, "glucose_output") < 0.1, "sin salida de glucosa (%.3g)", obs(s, "glucose_output"));
         }},
        {"ifh", 1.0, [](Simulator& s) {
             CHECK(s.concentration("f1p") > 5, "se acumula fructosa-1-fosfato (%.2f mM)", s.concentration("f1p"));
         }},
        {"mcad", 2.0, [](Simulator& s) {
             CHECK(obs(s, "ketone_output") < 0.1, "hipocetosis (%.3g)", obs(s, "ketone_output"));
         }},
        {"deficit_otc", 2.0, [](Simulator& s) {
             CHECK(s.concentration("nh4_m") > 0.15, "hiperamonemia (%.3g mM)", s.concentration("nh4_m"));
         }},
    };
    for (auto& c : cases) {
        Simulator sim(model);
        CHECK(sim.applyScenario(c.scenario), "escenario %s", c.scenario.c_str());
        int steps = sim.advance(c.hours * 3600);
        CHECK(steps > 0, "%s: fallo de integración: %s", c.scenario.c_str(), sim.lastError().c_str());
        std::printf("  %s (%.1f h)\n", c.scenario.c_str(), c.hours);
        c.check(sim);
        testSecondLaw(sim);
    }
}

int main() {
    testJson();
    Model model = Model::load(CELL_MODEL_PATH);
    {
        Simulator sim(model);
        sim.applyScenario("postabsortivo");
        testConservation(sim);
        testSecondLaw(sim);
    }
    testCApi();
    testPhysiology(model);
    std::printf("\n%d comprobaciones, %d fallos\n", g_checks, g_failures);
    return g_failures == 0 ? 0 : 1;
}
