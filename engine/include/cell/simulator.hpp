// Simulador del hepatocito: ecuaciones de balance de masa, leyes cinéticas modulares con
// restricción termodinámica (Haldane), bioenergética de la membrana interna mitocondrial y
// señalización hormonal (insulina/glucagón → AMPc → PKA → fosforilación de enzimas).
#pragma once

#include <memory>
#include <string>
#include <vector>

#include "cell/model.hpp"
#include "cell/solver.hpp"

namespace cell {

struct Observable {
    std::string id, name, unit, description;
};

class Simulator {
public:
    explicit Simulator(Model model);

    const Model& model() const { return model_; }

    void reset();
    double time() const { return t_; }
    // Avanza dt segundos de tiempo simulado; devuelve los pasos aceptados o −1 si falla.
    int advance(double dt, int maxSteps = 100000);
    const std::string& lastError() const { return error_; }

    // Estado
    const std::vector<double>& concentrations() const { return y_; }
    // Concentración de una especie por id (NaN si no existe).
    double concentration(const std::string& id) const {
        int i = model_.speciesIndex(id);
        return i < 0 ? std::numeric_limits<double>::quiet_NaN() : y_[i];
    }
    bool setConcentration(const std::string& id, double value);
    bool setParameter(const std::string& id, double value);
    double parameter(const std::string& id) const;
    // Factor de actividad de una enzima (por id de reacción o por gen, p. ej. "ALDOB")
    int setEnzymeFactor(const std::string& reactionOrGene, double factor);
    double enzymeFactor(int reaction) const { return enzymeFactor_[reaction]; }
    bool applyScenario(const std::string& id);
    const std::string& scenario() const { return scenario_; }

    // Resultados derivados del estado actual
    void fluxes(std::vector<double>& v) const;                 // mM/s
    void deltaG(std::vector<double>& dg) const;                // kJ/mol (incluye el término de membrana)
    void signals(std::vector<double>& s) const;                // SIG_COUNT valores en [0,1]
    const std::vector<Observable>& observableInfo() const { return observables_; }
    void observables(std::vector<double>& out) const;

    // Sensibilidad (control de flujo) por diferencias finitas: d ln J / d ln E_k
    double fluxControl(int targetReaction, int enzymeReaction, double settleTime);

    std::string describe() const;  // JSON con la estructura del modelo para la interfaz
    const SolverStats& solverStats() const { return solver_->stats(); }

    // Ecuaciones (público para pruebas)
    void rhs(const std::vector<double>& y, std::vector<double>& dydt) const;
    void rates(const std::vector<double>& y, const std::vector<double>& sig, std::vector<double>& v) const;
    void computeSignals(const std::vector<double>& y, std::vector<double>& sig) const;
    double paramValue(int i) const { return params_[i]; }

private:
    Model model_;
    std::vector<double> y_, params_, enzymeFactor_;
    std::vector<double> invVolume_;
    double t_ = 0.0;
    std::string error_, scenario_;
    std::unique_ptr<RosenbrockSolver> solver_;
    std::vector<Observable> observables_;
    mutable std::vector<double> sigScratch_, vScratch_;

    // Índices de parámetros usados por el código (−1 si el modelo no los define)
    int pInsulin_ = -1, pGlucagon_ = -1, pPancreas_ = -1, pUncoupler_ = -1, pLeak_ = -1;
    int sGlcBlood_ = -1, sGlcCyto_ = -1, sAtp_ = -1, sAdp_ = -1, sAmp_ = -1;
    int sNadm_ = -1, sNadhm_ = -1, sAccoam_ = -1, sCoam_ = -1, sPyrm_ = -1;

    void buildObservables();
    double hormone(int param, const std::vector<double>& y, bool insulin) const;
    double reactionDeltaG(const Reaction& r, const std::vector<double>& y) const;
    double membraneTermKJ(const Reaction& r, double dpsi) const;  // kJ/mol
    int idx(const char* id) const { return model_.speciesIndex(id); }
    int reactionIndex(const char* id) const { return model_.reactionIndex(id); }
};

}  // namespace cell
