#include "cell/cell_api.h"

#include <algorithm>
#include <cstring>
#include <exception>
#include <string>

#include "cell/simulator.hpp"

namespace {

thread_local std::string g_error;

struct Handle {
    cell::Simulator sim;
    std::string text;  // almacenamiento de las cadenas devueltas
    explicit Handle(cell::Model m) : sim(std::move(m)) {}
};

Handle* H(cell_handle h) { return static_cast<Handle*>(h); }

template <class F>
auto guard(F&& f, decltype(f()) fallback) -> decltype(f()) {
    try {
        return f();
    } catch (const std::exception& e) {
        g_error = e.what();
    } catch (...) {
        g_error = "error desconocido";
    }
    return fallback;
}

int copyOut(const std::vector<double>& v, double* out, int n) {
    if (!out || n <= 0) return 0;
    int m = std::min<int>(n, int(v.size()));
    std::memcpy(out, v.data(), sizeof(double) * size_t(m));
    return m;
}

}  // namespace

extern "C" {

const char* cell_version(void) { return "0.1.0"; }
const char* cell_last_error(void) { return g_error.c_str(); }

cell_handle cell_create(const char* path) {
    return guard([&]() -> cell_handle {
        if (!path) throw std::runtime_error("ruta del modelo nula");
        return new Handle(cell::Model::load(path));
    }, nullptr);
}

cell_handle cell_create_from_string(const char* json) {
    return guard([&]() -> cell_handle {
        if (!json) throw std::runtime_error("modelo nulo");
        return new Handle(cell::Model::fromJson(cell::Json::parse(json)));
    }, nullptr);
}

void cell_destroy(cell_handle h) { delete H(h); }

const char* cell_describe(cell_handle h) {
    return guard([&]() -> const char* {
        H(h)->text = H(h)->sim.describe();
        return H(h)->text.c_str();
    }, "");
}

int cell_species_count(cell_handle h) { return int(H(h)->sim.model().species.size()); }
int cell_reaction_count(cell_handle h) { return int(H(h)->sim.model().reactions.size()); }
int cell_observable_count(cell_handle h) { return int(H(h)->sim.observableInfo().size()); }
int cell_signal_count(cell_handle) { return cell::SIG_COUNT; }

void cell_reset(cell_handle h) { H(h)->sim.reset(); }
double cell_time(cell_handle h) { return H(h)->sim.time(); }

int cell_advance(cell_handle h, double dt, int max_steps) {
    return guard([&]() -> int {
        int s = H(h)->sim.advance(dt, max_steps);
        if (s < 0) g_error = H(h)->sim.lastError();
        return s;
    }, -1);
}

int cell_get_concentrations(cell_handle h, double* out, int n) { return copyOut(H(h)->sim.concentrations(), out, n); }

int cell_get_fluxes(cell_handle h, double* out, int n) {
    std::vector<double> v;
    H(h)->sim.fluxes(v);
    return copyOut(v, out, n);
}

int cell_get_delta_g(cell_handle h, double* out, int n) {
    std::vector<double> v;
    H(h)->sim.deltaG(v);
    return copyOut(v, out, n);
}

int cell_get_signals(cell_handle h, double* out, int n) {
    std::vector<double> v;
    H(h)->sim.signals(v);
    return copyOut(v, out, n);
}

int cell_get_observables(cell_handle h, double* out, int n) {
    std::vector<double> v;
    H(h)->sim.observables(v);
    return copyOut(v, out, n);
}

int cell_set_concentrations(cell_handle h, const double* values, int n) {
    auto& sim = H(h)->sim;
    const auto& sp = sim.model().species;
    int m = std::min<int>(n, int(sp.size()));
    for (int i = 0; i < m; ++i) sim.setConcentration(sp[i].id, values[i]);
    return m;
}

int cell_set_concentration(cell_handle h, const char* id, double value) {
    if (!H(h)->sim.setConcentration(id ? id : "", value)) { g_error = H(h)->sim.lastError(); return 0; }
    return 1;
}

int cell_set_parameter(cell_handle h, const char* id, double value) {
    if (!H(h)->sim.setParameter(id ? id : "", value)) { g_error = H(h)->sim.lastError(); return 0; }
    return 1;
}

double cell_get_parameter(cell_handle h, const char* id) { return H(h)->sim.parameter(id ? id : ""); }

int cell_set_enzyme_factor(cell_handle h, const char* key, double factor) {
    int n = H(h)->sim.setEnzymeFactor(key ? key : "", factor);
    if (n == 0) g_error = H(h)->sim.lastError();
    return n > 0 ? 1 : 0;
}

double cell_get_enzyme_factor(cell_handle h, int reaction) {
    auto& sim = H(h)->sim;
    if (reaction < 0 || reaction >= int(sim.model().reactions.size())) return 0.0;
    return sim.enzymeFactor(reaction);
}

int cell_apply_scenario(cell_handle h, const char* id) {
    if (!H(h)->sim.applyScenario(id ? id : "")) { g_error = H(h)->sim.lastError(); return 0; }
    return 1;
}

double cell_flux_control(cell_handle h, int target, int enzyme, double settle) {
    return guard([&]() -> double {
        auto& sim = H(h)->sim;
        int n = int(sim.model().reactions.size());
        if (target < 0 || target >= n || enzyme < 0 || enzyme >= n) throw std::runtime_error("índice de reacción fuera de rango");
        return sim.fluxControl(target, enzyme, settle);
    }, 0.0);
}

}  // extern "C"
