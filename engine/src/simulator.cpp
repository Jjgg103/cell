#include "cell/simulator.hpp"

#include <algorithm>
#include <cmath>
#include <numeric>

namespace cell {

namespace {
constexpr double kLn10 = 2.302585092994046;

// Constantes del módulo de señalización (pueden sobrescribirse en "signaling" del JSON)
struct SignalingConstants {
    double insulinK = 200.0;      // pM, semiocupación del receptor de insulina
    double glucagonK = 30.0;      // pM, semiocupación del receptor de glucagón
    double kAC = 1.0e-4;          // mM/s, síntesis de AMPc por adenilato ciclasa
    double kPDE = 0.1;            // 1/s, hidrólisis de AMPc por fosfodiesterasa
    double pdeInsulin = 2.0;      // activación de PDE3B por insulina
    double pkaK = 3.0e-4;         // mM de AMPc para PKA semiactiva
    double kKinase = 0.01;        // 1/s
    double kPhosphatase = 0.01;   // 1/s
    double ampkK = 0.15;          // AMP/ATP de semiactivación de AMPK
    double tauGng = 7200.0;       // s, programa transcripcional de ayuno
    double tauLipo = 21600.0;     // s, programa lipogénico
};

SignalingConstants signalingConstants(const Json& j) {
    SignalingConstants c;
    c.insulinK = j["insulin_K"].number(c.insulinK);
    c.glucagonK = j["glucagon_K"].number(c.glucagonK);
    c.kAC = j["k_AC"].number(c.kAC);
    c.kPDE = j["k_PDE"].number(c.kPDE);
    c.pdeInsulin = j["pde_insulin"].number(c.pdeInsulin);
    c.pkaK = j["pka_K"].number(c.pkaK);
    c.kKinase = j["k_kinase"].number(c.kKinase);
    c.kPhosphatase = j["k_phosphatase"].number(c.kPhosphatase);
    c.ampkK = j["ampk_K"].number(c.ampkK);
    c.tauGng = j["tau_gng"].number(c.tauGng);
    c.tauLipo = j["tau_lipo"].number(c.tauLipo);
    return c;
}

inline double pos(double x) { return x > 0.0 ? x : 0.0; }
}  // namespace

Simulator::Simulator(Model model) : model_(std::move(model)) {
    const int n = int(model_.species.size());
    invVolume_.resize(n);
    for (int i = 0; i < n; ++i) {
        double v = model_.compartments[model_.species[i].compartment].volume;
        invVolume_[i] = v > 0 ? 1.0 / v : 0.0;
    }
    pInsulin_ = model_.parameterIndex("insulin");
    pGlucagon_ = model_.parameterIndex("glucagon");
    pPancreas_ = model_.parameterIndex("pancreas_auto");
    pUncoupler_ = model_.parameterIndex("uncoupler");
    sGlcBlood_ = idx("glc_b");
    sGlcCyto_ = idx("glc_c");
    sAtp_ = idx("atp_c");
    sAdp_ = idx("adp_c");
    sAmp_ = idx("amp_c");
    sNadm_ = idx("nad_m");
    sNadhm_ = idx("nadh_m");
    sAccoam_ = idx("accoa_m");
    sCoam_ = idx("coa_m");
    sPyrm_ = idx("pyr_m");

    solver_ = std::make_unique<RosenbrockSolver>(n, [this](const std::vector<double>& y, std::vector<double>& d) { rhs(y, d); });
    for (int i = 0; i < n; ++i) {
        solver_->frozen[i] = model_.species[i].fixed ? 1 : 0;
        solver_->allowNegative[i] = model_.species[i].kind == SpeciesKind::Potential ? 1 : 0;
    }
    const Json& so = model_.raw["solver"];
    solver_->options.rtol = so["rtol"].number(solver_->options.rtol);
    solver_->options.atol = so["atol"].number(solver_->options.atol);
    solver_->options.hmax = so["hmax"].number(solver_->options.hmax);
    buildObservables();
    reset();
}

void Simulator::reset() {
    y_.resize(model_.species.size());
    for (size_t i = 0; i < y_.size(); ++i) y_[i] = model_.species[i].initial;
    params_.resize(model_.parameters.size());
    for (size_t i = 0; i < params_.size(); ++i) params_[i] = model_.parameters[i].value;
    enzymeFactor_.assign(model_.reactions.size(), 1.0);
    t_ = 0.0;
    scenario_.clear();
    error_.clear();
    solver_->resetStep();
}

bool Simulator::setConcentration(const std::string& id, double value) {
    int i = model_.speciesIndex(id);
    if (i < 0) { error_ = "especie desconocida: " + id; return false; }
    y_[i] = model_.species[i].kind == SpeciesKind::Potential ? value : std::max(0.0, value);
    solver_->resetStep();
    return true;
}

bool Simulator::setParameter(const std::string& id, double value) {
    int i = model_.parameterIndex(id);
    if (i < 0) { error_ = "parámetro desconocido: " + id; return false; }
    params_[i] = value;
    solver_->resetStep();
    return true;
}

double Simulator::parameter(const std::string& id) const {
    int i = model_.parameterIndex(id);
    return i < 0 ? std::nan("") : params_[i];
}

int Simulator::setEnzymeFactor(const std::string& key, double factor) {
    int count = 0;
    for (size_t r = 0; r < model_.reactions.size(); ++r) {
        auto& rx = model_.reactions[r];
        if (rx.id == key || (!rx.gene.empty() && rx.gene == key)) {
            enzymeFactor_[r] = std::max(0.0, factor);
            ++count;
        }
    }
    if (count == 0) error_ = "enzima desconocida: " + key;
    solver_->resetStep();
    return count;
}

bool Simulator::applyScenario(const std::string& id) {
    const Scenario* sc = model_.scenario(id);
    if (!sc) { error_ = "escenario desconocido: " + id; return false; }
    for (size_t i = 0; i < params_.size(); ++i) params_[i] = model_.parameters[i].value;
    enzymeFactor_.assign(model_.reactions.size(), 1.0);
    // Las especies de frontera vuelven a su valor por defecto antes de aplicar el escenario
    for (size_t i = 0; i < y_.size(); ++i)
        if (model_.species[i].fixed) y_[i] = model_.species[i].initial;
    for (auto& kv : sc->species) setConcentration(kv.first, kv.second);
    for (auto& kv : sc->parameters) setParameter(kv.first, kv.second);
    for (auto& kv : sc->enzymes)
        if (setEnzymeFactor(kv.first, kv.second) == 0) return false;
    scenario_ = id;
    solver_->resetStep();
    return true;
}

int Simulator::advance(double dt, int maxSteps) {
    if (dt <= 0) return 0;
    int steps = solver_->advance(y_, t_, dt, maxSteps);
    if (steps < 0) error_ = solver_->lastError();
    return steps;
}

// ------------------------------------------------------------------ señalización
double Simulator::hormone(int param, const std::vector<double>& y, bool insulin) const {
    bool autoPancreas = pPancreas_ >= 0 && params_[pPancreas_] > 0.5;
    if (autoPancreas && sGlcBlood_ >= 0) {
        // Respuesta pancreática (células β y α) a la glucemia: curvas sigmoides
        double g = y[sGlcBlood_];
        if (insulin) return 20.0 + 480.0 * std::pow(g, 4) / (std::pow(8.0, 4) + std::pow(g, 4));
        return 8.0 + 90.0 / (1.0 + std::pow(g / 4.5, 4));
    }
    return param >= 0 ? params_[param] : (insulin ? 60.0 : 20.0);
}

void Simulator::computeSignals(const std::vector<double>& y, std::vector<double>& sig) const {
    static thread_local SignalingConstants c;
    static thread_local const Json* cachedFor = nullptr;
    if (cachedFor != &model_.raw) { c = signalingConstants(model_.raw["signaling"]); cachedFor = &model_.raw; }
    sig.assign(SIG_COUNT, 0.0);
    double ins = hormone(pInsulin_, y, true);
    double glg = hormone(pGlucagon_, y, false);
    sig[SIG_INSULIN] = ins / (ins + c.insulinK);
    sig[SIG_GLUCAGON] = glg / (glg + c.glucagonK);
    double camp = model_.idxCamp >= 0 ? pos(y[model_.idxCamp]) : 0.0;
    sig[SIG_PKA] = camp * camp / (camp * camp + c.pkaK * c.pkaK);
    sig[SIG_PHOSPHO] = model_.idxPhospho >= 0 ? std::clamp(y[model_.idxPhospho], 0.0, 1.0) : 0.0;
    if (sAtp_ >= 0 && sAmp_ >= 0) {
        double r = pos(y[sAmp_]) / std::max(pos(y[sAtp_]), 1e-6);
        sig[SIG_AMPK] = r * r / (r * r + c.ampkK * c.ampkK);
    }
    // PDH: equilibrio entre PDK (activada por acetil-CoA/CoA y NADH/NAD+, inhibida por piruvato,
    // inducida en ayuno) y PDP (activada por insulina) — Lehninger cap. 16.3
    if (sNadm_ >= 0 && sNadhm_ >= 0 && sAccoam_ >= 0 && sCoam_ >= 0 && sPyrm_ >= 0) {
        double ra = pos(y[sAccoam_]) / std::max(pos(y[sCoam_]), 1e-6);
        double rn = pos(y[sNadhm_]) / std::max(pos(y[sNadm_]), 1e-6);
        double gng = model_.idxGngGene >= 0 ? std::clamp(y[model_.idxGngGene], 0.0, 1.0) : 0.5;
        double kPDK = (0.5 + 3.0 * gng) * (1.0 + ra) * (1.0 + rn) / (1.0 + pos(y[sPyrm_]) / 0.1);
        double kPDP = 0.5 + 2.0 * sig[SIG_INSULIN];
        sig[SIG_PDH] = kPDP / (kPDP + kPDK);
    }
    sig[SIG_GNG_GENE] = model_.idxGngGene >= 0 ? std::clamp(y[model_.idxGngGene], 0.0, 1.0) : 0.5;
    sig[SIG_LIPO_GENE] = model_.idxLipoGene >= 0 ? std::clamp(y[model_.idxLipoGene], 0.0, 1.0) : 0.5;
}

// ------------------------------------------------------------------ cinética
double Simulator::membraneTermKJ(const Reaction& r, double dpsi) const {
    if (r.z == 0.0 && r.nH == 0.0) return 0.0;
    double RT = model_.RT();
    return (r.z * phys::F * dpsi * 1e-3 + r.nH * kLn10 * RT * model_.deltaPH) / phys::kJ;
}

void Simulator::rates(const std::vector<double>& y, const std::vector<double>& sig, std::vector<double>& v) const {
    const auto& R = model_.reactions;
    v.resize(R.size());
    const double RT = model_.RT();
    const double dpsi = y[model_.idxDpsi];
    for (size_t k = 0; k < R.size(); ++k) {
        const Reaction& r = R[k];
        double rate = 0.0;
        if (r.law == RateLaw::Leak) {
            // Fuga de protones a través de la membrana interna, proporcional a la fuerza protón-motriz
            double dp = dpsi + 1e3 * kLn10 * RT / phys::F * model_.deltaPH;  // mV
            double unc = pUncoupler_ >= 0 ? params_[pUncoupler_] : 1.0;
            rate = r.vmax * unc * dp;
        } else {
            double fwd = 1.0, den_s = 1.0, den_p = 1.0, prodP = 1.0, ksProd = 1.0;
            double polySat = 1.0;  // saturación por polímeros (fuera del término de masas)
            for (const Term& t : r.substrates) {
                double s = pos(y[t.species]);
                double x = s / t.K;
                if (r.reversible && model_.species[t.species].polymer) {
                    polySat *= x / (1.0 + x);
                } else if (r.reversible) {
                    fwd *= t.stoich == 1.0 ? x : std::pow(x, t.stoich);
                    den_s *= t.stoich == 1.0 ? (1.0 + x) : std::pow(1.0 + x, t.stoich);
                    ksProd *= t.stoich == 1.0 ? t.K : std::pow(t.K, t.stoich);
                } else if (t.hill != 1.0) {
                    double xh = std::pow(x, t.hill);
                    fwd *= xh;
                    den_s *= 1.0 + xh;
                } else {
                    fwd *= x;
                    den_s *= 1.0 + x;
                }
            }
            double num = fwd;
            double den = den_s;
            if (r.reversible) {
                for (const Term& t : r.products) {
                    if (model_.species[t.species].polymer) continue;
                    double p = pos(y[t.species]);
                    double x = p / t.K;
                    prodP *= t.stoich == 1.0 ? p : std::pow(p, t.stoich);
                    den_p *= t.stoich == 1.0 ? (1.0 + x) : std::pow(1.0 + x, t.stoich);
                }
                double keqEff = r.keq * std::exp(-membraneTermKJ(r, dpsi) * phys::kJ / RT);
                num = fwd - prodP / (keqEff * ksProd);
                den = den_s + den_p - 1.0;
            }
            rate = r.vmax * polySat * num / den;
        }
        // Regulación alostérica
        for (const Modifier& m : r.modifiers) {
            double x = pos(y[m.species]);
            if (m.ratioDen >= 0) x /= std::max(pos(y[m.ratioDen]), 1e-9);
            if (m.relief >= 0) x /= 1.0 + pos(y[m.relief]) / m.reliefK;
            double xn = m.n == 1.0 ? x / m.K : std::pow(x / m.K, m.n);
            if (m.kind == Modifier::Kind::Activator) rate *= m.basal + (1.0 - m.basal) * xn / (1.0 + xn);
            else rate *= m.basal + (1.0 - m.basal) / (1.0 + xn);
        }
        // Modificación covalente / inducción
        for (const SignalControl& s : r.signals) {
            double sv = sig[s.index];
            rate *= s.activeWhenHigh ? (1.0 - s.weight + s.weight * sv) : (1.0 - s.weight * sv);
        }
        if (r.scaleIndex >= 0) rate *= params_[r.scaleIndex];
        v[k] = rate * enzymeFactor_[k];
    }
}

void Simulator::rhs(const std::vector<double>& y, std::vector<double>& dydt) const {
    static thread_local SignalingConstants c;
    static thread_local const Json* cachedFor = nullptr;
    if (cachedFor != &model_.raw) { c = signalingConstants(model_.raw["signaling"]); cachedFor = &model_.raw; }

    std::vector<double>& sig = sigScratch_;
    std::vector<double>& v = vScratch_;
    computeSignals(y, sig);
    rates(y, sig, v);
    dydt.assign(y.size(), 0.0);
    double dpsiCurrent = 0.0;
    const auto& R = model_.reactions;
    for (size_t k = 0; k < R.size(); ++k) {
        const Reaction& r = R[k];
        double vk = v[k];
        for (const Term& t : r.substrates) dydt[t.species] -= t.stoich * vk;
        for (const Term& t : r.products) dydt[t.species] += t.stoich * vk;
        if (r.z != 0.0) dpsiCurrent += r.z * vk;
    }
    for (size_t i = 0; i < y.size(); ++i) {
        const Species& s = model_.species[i];
        if (s.fixed) dydt[i] = 0.0;
        else if (s.kind == SpeciesKind::Metabolite) dydt[i] *= invVolume_[i];
    }
    dydt[model_.idxDpsi] = dpsiCurrent / model_.membraneCapacitance;

    // Dinámica de la señalización (Lehninger caps. 12, 15 y 23)
    double ins = sig[SIG_INSULIN], glg = sig[SIG_GLUCAGON];
    if (model_.idxCamp >= 0) {
        double camp = pos(y[model_.idxCamp]);
        dydt[model_.idxCamp] = c.kAC * (0.05 + glg) - c.kPDE * (1.0 + c.pdeInsulin * ins) * camp;
    }
    if (model_.idxPhospho >= 0) {
        double phi = std::clamp(y[model_.idxPhospho], 0.0, 1.0);
        double glc = sGlcCyto_ >= 0 ? pos(y[sGlcCyto_]) : 5.0;
        double kin = c.kKinase * (0.05 + 3.0 * sig[SIG_PKA]);
        // PP1 activada por insulina y por glucosa (la fosforilasa a unida a glucosa libera PP1)
        double pho = c.kPhosphatase * (0.2 + 3.0 * ins + glc / (glc + 15.0));
        dydt[model_.idxPhospho] = kin * (1.0 - phi) - pho * phi;
    }
    if (model_.idxGngGene >= 0) {
        double target = glg / (glg + ins + 0.1);
        dydt[model_.idxGngGene] = (target - y[model_.idxGngGene]) / c.tauGng;
    }
    if (model_.idxLipoGene >= 0) {
        double glc = sGlcCyto_ >= 0 ? pos(y[sGlcCyto_]) : 5.0;
        double target = ins / (ins + 0.3) * (0.5 + 0.5 * glc / (glc + 7.0));
        dydt[model_.idxLipoGene] = (target - y[model_.idxLipoGene]) / c.tauLipo;
    }
}

void Simulator::fluxes(std::vector<double>& v) const {
    std::vector<double> sig;
    computeSignals(y_, sig);
    rates(y_, sig, v);
}

void Simulator::signals(std::vector<double>& s) const { computeSignals(y_, s); }

double Simulator::reactionDeltaG(const Reaction& r, const std::vector<double>& y) const {
    const double RT = model_.RT();
    double dpsi = y[model_.idxDpsi];
    if (r.law == RateLaw::Leak) {
        Reaction proton = r;
        return membraneTermKJ(proton, dpsi);
    }
    if (!std::isfinite(r.dG0)) return std::nan("");
    double lnQ = 0.0;
    for (const Term& t : r.substrates)
        if (!model_.species[t.species].polymer) lnQ -= t.stoich * std::log(std::max(y[t.species], 1e-9) * 1e-3);
    for (const Term& t : r.products)
        if (!model_.species[t.species].polymer) lnQ += t.stoich * std::log(std::max(y[t.species], 1e-9) * 1e-3);
    return r.dG0 + RT * lnQ / phys::kJ + membraneTermKJ(r, dpsi);
}

void Simulator::deltaG(std::vector<double>& dg) const {
    dg.resize(model_.reactions.size());
    for (size_t k = 0; k < dg.size(); ++k) dg[k] = reactionDeltaG(model_.reactions[k], y_);
}

// ------------------------------------------------------------------ observables
void Simulator::buildObservables() {
    observables_ = {
        {"glucose_output", "Producción hepática de glucosa", "µmol/g/min", "Salida neta de glucosa a la sangre (negativo: captación)"},
        {"glycogen", "Glucógeno", "mM glc", "Reserva de glucógeno en unidades de glucosilo"},
        {"lactate_uptake", "Captación de lactato", "µmol/g/min", "Ciclo de Cori: lactato tomado de la sangre"},
        {"alanine_uptake", "Captación de alanina", "µmol/g/min", "Ciclo glucosa–alanina"},
        {"ffa_uptake", "Captación de ácidos grasos", "µmol/g/min", "Palmitato tomado de la sangre"},
        {"ketone_output", "Salida de cuerpos cetónicos", "µmol/g/min", "Acetoacetato + β-hidroxibutirato"},
        {"urea_output", "Síntesis de urea", "µmol/g/min", "Urea liberada a la sangre"},
        {"vldl_output", "Secreción de VLDL-TAG", "µmol/g/min", "Triacilgliceroles exportados"},
        {"o2_consumption", "Consumo de O₂", "µmol/g/min", "O₂ reducido por el complejo IV"},
        {"atp_synthesis", "Síntesis de ATP (ATP sintasa)", "µmol/g/min", "Fosforilación oxidativa"},
        {"p_o_ratio", "Cociente P/O", "", "ATP de la ATP sintasa por átomo de O reducido"},
        {"atp_adp_c", "ATP/ADP citosólico", "", ""},
        {"energy_charge", "Carga energética", "", "(ATP + ½ADP)/(ATP + ADP + AMP), Atkinson"},
        {"nadh_nad_c", "NADH/NAD⁺ citosólico", "", ""},
        {"nadh_nad_m", "NADH/NAD⁺ mitocondrial", "", ""},
        {"nadph_nadp", "NADPH/NADP⁺ citosólico", "", ""},
        {"dpsi", "Potencial de membrana ΔΨm", "mV", "Interior de la matriz negativo"},
        {"dp", "Fuerza protón-motriz Δp", "mV", "ΔΨ + (2,303RT/F)ΔpH"},
        {"glycolysis", "Flujo glucolítico (PK)", "µmol/g/min", ""},
        {"gluconeogenesis", "Flujo gluconeogénico (FBPasa−PFK)", "µmol/g/min", ""},
        {"tca", "Flujo del ciclo de Krebs (CS)", "µmol/g/min", ""},
        {"beta_oxidation", "β-oxidación (palmitoil-CoA)", "µmol/g/min", ""},
        {"lipogenesis", "Síntesis de palmitato (FAS)", "µmol/g/min", ""},
        {"cholesterol_synthesis", "Síntesis de mevalonato (HMGCR)", "µmol/g/min", ""},
        {"ethanol_oxidation", "Oxidación de etanol", "µmol/g/min", "ADH + CYP2E1"},
        {"ppp", "Rama oxidativa de las pentosas", "µmol/g/min", "G6PDH"},
        {"insulin_pM", "Insulina", "pM", ""},
        {"glucagon_pM", "Glucagón", "pM", ""},
        {"lactate_pyruvate", "Lactato/piruvato citosólico", "", ""},
        {"bhb_acac", "β-hidroxibutirato/acetoacetato", "", ""},
        {"proteolysis", "Proteólisis (aminoácidos liberados)", "µmol/g/min", "Restos aminoacilo representados liberados por proteasoma y autofagia"},
        {"aa_catabolism", "Catabolismo de aminoácidos", "µmol/g/min", "ALT + AST citosólica + serina deshidratasa + TAT + BCKDH"},
        {"phe_hydroxylation", "Fenilalanina hidroxilasa", "µmol/g/min", "Fenilalanina → tirosina (BH₄)"},
        {"phe_c", "Fenilalanina intracelular", "mM", "Se acumula en la fenilcetonuria"},
    };
}

void Simulator::observables(std::vector<double>& out) const {
    std::vector<double> v, sig;
    computeSignals(y_, sig);
    rates(y_, sig, v);
    auto flux = [&](const char* id) {
        int k = model_.reactionIndex(id);
        return k >= 0 ? v[k] : 0.0;
    };
    auto conc = [&](const char* id) {
        int i = model_.speciesIndex(id);
        return i >= 0 ? y_[i] : std::nan("");
    };
    auto ratio = [&](const char* a, const char* b) { return conc(a) / std::max(conc(b), 1e-12); };
    const double perMin = 60.0;  // mM/s → µmol/(mL·min) ≈ µmol/(g·min)
    double atp = conc("atp_c"), adp = conc("adp_c"), amp = conc("amp_c");
    double o2 = 0.5 * flux("CIII_IV");
    out = {
        -flux("GLUT2") * perMin,
        conc("glycogen"),
        flux("MCT1") * perMin,
        flux("ALA_T") * perMin,
        flux("FATP") * perMin,
        (flux("ACAC_T") + flux("BHB_T")) * perMin,
        flux("UREA_T") * perMin,
        flux("VLDL") * perMin,
        o2 * perMin,
        flux("ATPS") * perMin,
        flux("CIII_IV") > 1e-12 ? flux("ATPS") / flux("CIII_IV") : 0.0,
        atp / std::max(adp, 1e-12),
        (atp + 0.5 * adp) / std::max(atp + adp + amp, 1e-12),
        ratio("nadh_c", "nad_c"),
        ratio("nadh_m", "nad_m"),
        ratio("nadph_c", "nadp_c"),
        y_[model_.idxDpsi],
        y_[model_.idxDpsi] + 1e3 * kLn10 * model_.RT() / phys::F * model_.deltaPH,
        flux("PK") * perMin,
        (flux("FBP1") - flux("PFK1")) * perMin,
        flux("CS") * perMin,
        flux("BOX") * perMin,
        flux("FASN") * perMin,
        flux("HMGCR") * perMin,
        (flux("ADH1") + flux("CYP2E1")) * perMin,
        flux("G6PDH") * perMin,
        hormone(pInsulin_, y_, true),
        hormone(pGlucagon_, y_, false),
        ratio("lac_c", "pyr_c"),
        ratio("bhb_m", "acac_m"),
        flux("PROTEOL") * 0.439 * perMin,
        (flux("ALT") + flux("GOT1") + flux("SDS") + flux("TAT") + flux("BCKDH")) * perMin,
        flux("PAH") * perMin,
        conc("phe_c"),
    };
}

double Simulator::fluxControl(int target, int enzyme, double settleTime) {
    auto y0 = y_;
    double t0 = t_;
    auto f0 = enzymeFactor_;
    std::vector<double> v;
    advance(settleTime);
    fluxes(v);
    double J0 = v[target];
    y_ = y0; t_ = t0; solver_->resetStep();
    enzymeFactor_[enzyme] *= 1.01;
    advance(settleTime);
    fluxes(v);
    double J1 = v[target];
    y_ = y0; t_ = t0; enzymeFactor_ = f0; solver_->resetStep();
    if (std::fabs(J0) < 1e-15) return 0.0;
    return std::log(std::fabs(J1 / J0)) / std::log(1.01);
}

// ------------------------------------------------------------------ descripción para la interfaz
std::string Simulator::describe() const {
    Json d = Json::object();
    Json meta = Json::object();
    meta.set("name", Json(model_.name));
    meta.set("version", Json(model_.version));
    meta.set("description", Json(model_.description));
    meta.set("temperature", Json(model_.temperature));
    d.set("meta", meta);

    Json comps = Json::array();
    for (auto& c : model_.compartments) {
        Json o = Json::object();
        o.set("id", Json(c.id)); o.set("name", Json(c.name)); o.set("volume", Json(c.volume));
        o.set("boundary", Json(c.boundary));
        comps.push(o);
    }
    d.set("compartments", comps);

    Json sp = Json::array();
    for (auto& s : model_.species) {
        Json o = Json::object();
        o.set("id", Json(s.id)); o.set("name", Json(s.name)); o.set("comp", Json(s.compartmentId));
        o.set("unit", Json(s.unit)); o.set("fixed", Json(s.fixed)); o.set("currency", Json(s.currency));
        o.set("formula", Json(s.formula)); o.set("init", Json(s.initial)); o.set("polymer", Json(s.polymer));
        o.set("kind", Json(std::string(s.kind == SpeciesKind::Signal ? "signal" : s.kind == SpeciesKind::Potential ? "potential" : "metabolite")));
        sp.push(o);
    }
    d.set("species", sp);

    Json rx = Json::array();
    for (auto& r : model_.reactions) {
        Json o = Json::object();
        o.set("id", Json(r.id)); o.set("name", Json(r.name)); o.set("enzyme", Json(r.enzyme));
        o.set("gene", Json(r.gene)); o.set("ec", Json(r.ec)); o.set("eq", Json(r.equation));
        o.set("ref", Json(r.ref)); o.set("notes", Json(r.notes));
        o.set("reversible", Json(r.reversible)); o.set("vmax", Json(r.vmax));
        o.set("dG0", Json(r.dG0)); o.set("estimated", Json(r.keqEstimated));
        o.set("z", Json(r.z)); o.set("nH", Json(r.nH));
        Json pw = Json::array();
        for (auto& p : r.pathways) pw.push(Json(p));
        o.set("pathways", pw);
        auto terms = [&](const std::vector<Term>& ts) {
            Json a = Json::array();
            for (auto& t : ts) {
                Json tj = Json::object();
                tj.set("s", Json(model_.species[t.species].id));
                tj.set("n", Json(t.stoich));
                tj.set("K", Json(t.K));
                a.push(tj);
            }
            return a;
        };
        o.set("substrates", terms(r.substrates));
        o.set("products", terms(r.products));
        Json mods = Json::array();
        for (auto& m : r.modifiers) {
            Json mj = Json::object();
            mj.set("s", Json(m.label));
            mj.set("type", Json(std::string(m.kind == Modifier::Kind::Activator ? "act" : "inh")));
            mj.set("K", Json(m.K));
            mods.push(mj);
        }
        o.set("modifiers", mods);
        Json sigs = Json::array();
        for (auto& s : r.signals) {
            Json sj = Json::object();
            sj.set("s", Json(s.signal));
            sj.set("mode", Json(std::string(s.activeWhenHigh ? "on" : "off")));
            sj.set("w", Json(s.weight));
            sigs.push(sj);
        }
        o.set("signals", sigs);
        rx.push(o);
    }
    d.set("reactions", rx);

    Json pars = Json::array();
    for (auto& p : model_.parameters) {
        Json o = Json::object();
        o.set("id", Json(p.id)); o.set("name", Json(p.name)); o.set("unit", Json(p.unit));
        o.set("description", Json(p.description)); o.set("value", Json(p.value));
        o.set("min", Json(p.min)); o.set("max", Json(p.max)); o.set("log", Json(p.logScale));
        pars.push(o);
    }
    d.set("parameters", pars);

    Json pws = Json::array();
    for (auto& p : model_.pathways) {
        Json o = Json::object();
        o.set("id", Json(p.id)); o.set("name", Json(p.name)); o.set("chapter", Json(p.chapter));
        o.set("organelle", Json(p.organelle)); o.set("color", Json(p.color));
        o.set("description", Json(p.description)); o.set("layout", p.layout);
        Json rs = Json::array();
        for (auto& r : p.reactions) rs.push(Json(r));
        o.set("reactions", rs);
        pws.push(o);
    }
    d.set("pathways", pws);

    Json scs = Json::array();
    for (auto& s : model_.scenarios) {
        Json o = Json::object();
        o.set("id", Json(s.id)); o.set("name", Json(s.name)); o.set("description", Json(s.description));
        scs.push(o);
    }
    d.set("scenarios", scs);

    Json sigs = Json::array();
    for (int i = 0; i < SIG_COUNT; ++i) sigs.push(Json(std::string(Model::signalName(i))));
    d.set("signals", sigs);

    Json obs = Json::array();
    for (auto& o : observables_) {
        Json oj = Json::object();
        oj.set("id", Json(o.id)); oj.set("name", Json(o.name)); oj.set("unit", Json(o.unit));
        oj.set("description", Json(o.description));
        obs.push(oj);
    }
    d.set("observables", obs);
    d.set("organelles", model_.raw["organelles"]);
    d.set("channels", model_.raw["channels"]);
    return d.dump();
}

}  // namespace cell
