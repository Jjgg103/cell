// cell_cli: ejecuta el modelo del hepatocito desde la terminal.
//
//   cell_cli [--model data/hepatocyte.json] [--scenario alimentado] [--time 3600] [--report 600]
//            [--csv salida.csv] [--fluxes] [--dg] [--species glc_c,g6p,...] [--set param=valor]
//            [--enzyme GEN=factor] [--control objetivo]
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <fstream>
#include <iostream>
#include <sstream>
#include <string>
#include <vector>

#include "cell/simulator.hpp"

using namespace cell;

static std::vector<std::string> splitList(const std::string& s) {
    std::vector<std::string> out;
    std::stringstream ss(s);
    std::string item;
    while (std::getline(ss, item, ',')) if (!item.empty()) out.push_back(item);
    return out;
}

static void usage() {
    std::puts(
        "Uso: cell_cli [opciones]\n"
        "  --model RUTA        modelo JSON (por defecto data/hepatocyte.json)\n"
        "  --scenario ID       escenario a aplicar (ver --list)\n"
        "  --time S            tiempo simulado en segundos (por defecto 3600)\n"
        "  --report S          intervalo de informe (por defecto time/6)\n"
        "  --csv ARCHIVO       guarda la serie temporal (especies y observables)\n"
        "  --species a,b,c     especies a mostrar en el informe\n"
        "  --set id=valor      fija un parámetro o una concentración (repetible)\n"
        "  --enzyme id=factor  factor de actividad de una reacción o gen (repetible)\n"
        "  --fluxes            imprime todos los flujos al final\n"
        "  --dg                imprime ΔG de cada reacción al final\n"
        "  --control ID        coeficientes de control de flujo sobre la reacción ID\n"
        "  --list              lista escenarios, parámetros y rutas\n"
        "  --unit-rates        JSON con v/Vmax y ΔG de cada reacción en el estado inicial (calibración)\n");
}

int main(int argc, char** argv) {
    std::string modelPath = "data/hepatocyte.json";
    std::string scenario, csvPath, controlTarget;
    double tEnd = 3600, report = -1;
    bool showFluxes = false, showDg = false, list = false, unitRates = false;
    std::vector<std::string> speciesShow = {"glc_c", "g6p", "f26bp", "pep", "pyr_c", "lac_c", "glycogen", "atp_c", "adp_c", "amp_c",
                                            "accoa_m", "oaa_m", "malcoa", "tag", "nh4_m"};
    std::vector<std::pair<std::string, double>> sets, enzymes;

    for (int i = 1; i < argc; ++i) {
        std::string a = argv[i];
        auto next = [&]() -> std::string {
            if (i + 1 >= argc) { std::fprintf(stderr, "falta el valor de %s\n", a.c_str()); std::exit(2); }
            return argv[++i];
        };
        auto kv = [&](const std::string& s) {
            auto eq = s.find('=');
            if (eq == std::string::npos) { std::fprintf(stderr, "se esperaba id=valor: %s\n", s.c_str()); std::exit(2); }
            return std::make_pair(s.substr(0, eq), std::stod(s.substr(eq + 1)));
        };
        if (a == "--model") modelPath = next();
        else if (a == "--scenario") scenario = next();
        else if (a == "--time") tEnd = std::stod(next());
        else if (a == "--report") report = std::stod(next());
        else if (a == "--csv") csvPath = next();
        else if (a == "--species") speciesShow = splitList(next());
        else if (a == "--set") sets.push_back(kv(next()));
        else if (a == "--enzyme") enzymes.push_back(kv(next()));
        else if (a == "--fluxes") showFluxes = true;
        else if (a == "--dg") showDg = true;
        else if (a == "--control") controlTarget = next();
        else if (a == "--list") list = true;
        else if (a == "--unit-rates") unitRates = true;
        else if (a == "-h" || a == "--help") { usage(); return 0; }
        else { std::fprintf(stderr, "opción desconocida: %s\n", a.c_str()); usage(); return 2; }
    }
    if (report <= 0) report = tEnd / 6;

    try {
        Model loaded = Model::load(modelPath);
        if (unitRates)
            for (auto& r : loaded.reactions) r.vmax = 1.0;
        Simulator sim(std::move(loaded));
        const Model& m = sim.model();
        if (list) {
            std::printf("Modelo: %s %s — %zu especies, %zu reacciones, %zu rutas\n\nEscenarios:\n", m.name.c_str(), m.version.c_str(),
                        m.species.size(), m.reactions.size(), m.pathways.size());
            for (auto& s : m.scenarios) std::printf("  %-16s %s\n", s.id.c_str(), s.name.c_str());
            std::printf("\nParámetros:\n");
            for (auto& p : m.parameters) std::printf("  %-18s %8g %s  (%s)\n", p.id.c_str(), p.value, p.unit.c_str(), p.name.c_str());
            std::printf("\nRutas:\n");
            for (auto& p : m.pathways) std::printf("  %-24s %2zu reacciones  %s\n", p.id.c_str(), p.reactions.size(), p.name.c_str());
            return 0;
        }
        if (!scenario.empty() && !sim.applyScenario(scenario)) { std::fprintf(stderr, "%s\n", sim.lastError().c_str()); return 1; }
        for (auto& kv : sets) {
            if (m.parameterIndex(kv.first) >= 0) sim.setParameter(kv.first, kv.second);
            else if (!sim.setConcentration(kv.first, kv.second)) { std::fprintf(stderr, "%s\n", sim.lastError().c_str()); return 1; }
        }
        for (auto& kv : enzymes)
            if (sim.setEnzymeFactor(kv.first, kv.second) == 0) { std::fprintf(stderr, "%s\n", sim.lastError().c_str()); return 1; }

        if (unitRates) {
            std::vector<double> v, dg, sig;
            sim.fluxes(v);
            sim.deltaG(dg);
            sim.signals(sig);
            Json out = Json::object();
            Json rs = Json::array();
            for (size_t k = 0; k < v.size(); ++k) {
                Json o = Json::object();
                o.set("id", Json(m.reactions[k].id));
                o.set("unit", Json(v[k]));
                o.set("dG", Json(dg[k]));
                rs.push(o);
            }
            out.set("reactions", rs);
            Json sj = Json::object();
            for (int s = 0; s < SIG_COUNT; ++s) sj.set(Model::signalName(s), Json(sig[s]));
            out.set("signals", sj);
            std::puts(out.dump().c_str());
            return 0;
        }

        std::vector<int> showIdx;
        for (auto& s : speciesShow) {
            int i = m.speciesIndex(s);
            if (i < 0) { std::fprintf(stderr, "especie desconocida: %s\n", s.c_str()); return 1; }
            showIdx.push_back(i);
        }

        std::ofstream csv;
        std::vector<double> obs, vcsv;
        if (!csvPath.empty()) {
            csv.open(csvPath);
            csv << "t";
            for (auto& s : m.species) csv << "," << s.id;
            for (auto& o : sim.observableInfo()) csv << "," << o.id;
            for (auto& r : m.reactions) csv << ",v_" << r.id;
            csv << "\n";
        }
        auto writeCsv = [&]() {
            if (!csv.is_open()) return;
            sim.observables(obs);
            csv << sim.time();
            for (double c : sim.concentrations()) csv << "," << c;
            for (double o : obs) csv << "," << o;
            sim.fluxes(vcsv);
            for (double x : vcsv) csv << "," << x;
            csv << "\n";
        };

        std::printf("%10s", "t (s)");
        for (int i : showIdx) std::printf(" %10.10s", m.species[i].id.c_str());
        std::printf("\n");
        auto printRow = [&]() {
            std::printf("%10.0f", sim.time());
            for (int i : showIdx) std::printf(" %10.4g", sim.concentrations()[i]);
            std::printf("\n");
        };
        printRow();
        writeCsv();

        auto t0 = std::chrono::steady_clock::now();
        double csvStep = std::min(report, std::max(tEnd / 500.0, 1.0));
        double nextReport = report;
        while (sim.time() < tEnd - 1e-9) {
            double dt = std::min(csvStep, tEnd - sim.time());
            if (sim.advance(dt) < 0) { std::fprintf(stderr, "fallo de integración en t=%g: %s\n", sim.time(), sim.lastError().c_str()); return 1; }
            writeCsv();
            if (sim.time() >= nextReport - 1e-9) { printRow(); nextReport += report; }
        }
        double wall = std::chrono::duration<double>(std::chrono::steady_clock::now() - t0).count();
        auto& st = sim.solverStats();
        std::printf("\n%.0f s simulados en %.3f s de cálculo (%ld pasos, %ld rechazados, %ld jacobianos)\n\n", sim.time(), wall, st.steps,
                    st.rejected, st.jacobians);

        sim.observables(obs);
        std::printf("Observables:\n");
        for (size_t k = 0; k < obs.size(); ++k)
            std::printf("  %-42s %12.5g %s\n", sim.observableInfo()[k].name.c_str(), obs[k], sim.observableInfo()[k].unit.c_str());
        std::vector<double> sig;
        sim.signals(sig);
        std::printf("\nSeñales:\n");
        for (int s = 0; s < SIG_COUNT; ++s) std::printf("  %-12s %8.4f\n", Model::signalName(s), sig[s]);

        if (showFluxes || showDg) {
            std::vector<double> v, dg;
            sim.fluxes(v);
            sim.deltaG(dg);
            std::printf("\n%-12s %14s %12s  %s\n", "Reacción", "v (mM/s)", "ΔG (kJ/mol)", "Enzima");
            for (size_t k = 0; k < v.size(); ++k)
                std::printf("%-12s %14.5g %12.2f  %s\n", m.reactions[k].id.c_str(), v[k], dg[k], m.reactions[k].enzyme.c_str());
        }

        if (!controlTarget.empty()) {
            int target = m.reactionIndex(controlTarget);
            if (target < 0) { std::fprintf(stderr, "reacción desconocida: %s\n", controlTarget.c_str()); return 1; }
            std::printf("\nCoeficientes de control de flujo sobre %s (|C| > 0,02):\n", controlTarget.c_str());
            double sum = 0;
            for (size_t k = 0; k < m.reactions.size(); ++k) {
                double c = sim.fluxControl(target, int(k), 1800);
                sum += c;
                if (std::fabs(c) > 0.02) std::printf("  %-12s %8.3f\n", m.reactions[k].id.c_str(), c);
            }
            std::printf("  Suma (teorema de la suma ≈ 1): %.3f\n", sum);
        }
    } catch (const std::exception& e) {
        std::fprintf(stderr, "error: %s\n", e.what());
        return 1;
    }
    return 0;
}
