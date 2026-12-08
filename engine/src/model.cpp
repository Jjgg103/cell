#include "cell/model.hpp"

#include <cctype>
#include <sstream>

namespace cell {

static const char* kSignalNames[SIG_COUNT] = {
    "insulin", "glucagon", "pka", "phospho", "ampk", "pdh_a", "gng_gene", "lipo_gene"};

const char* Model::signalName(int s) { return (s >= 0 && s < SIG_COUNT) ? kSignalNames[s] : ""; }

int Model::signalIndex(const std::string& name) {
    for (int i = 0; i < SIG_COUNT; ++i)
        if (name == kSignalNames[i]) return i;
    return -1;
}

int Model::speciesIndex(const std::string& id) const {
    auto it = speciesMap_.find(id);
    return it == speciesMap_.end() ? -1 : it->second;
}
int Model::reactionIndex(const std::string& id) const {
    auto it = reactionMap_.find(id);
    return it == reactionMap_.end() ? -1 : it->second;
}
int Model::parameterIndex(const std::string& id) const {
    auto it = parameterMap_.find(id);
    return it == parameterMap_.end() ? -1 : it->second;
}
int Model::compartmentIndex(const std::string& id) const {
    auto it = compartmentMap_.find(id);
    return it == compartmentMap_.end() ? -1 : it->second;
}
const Scenario* Model::scenario(const std::string& id) const {
    for (auto& s : scenarios)
        if (s.id == id) return &s;
    return nullptr;
}

void Model::buildIndex() {
    speciesMap_.clear(); reactionMap_.clear(); parameterMap_.clear(); compartmentMap_.clear();
    for (size_t i = 0; i < compartments.size(); ++i) compartmentMap_[compartments[i].id] = int(i);
    for (size_t i = 0; i < species.size(); ++i) {
        if (speciesMap_.count(species[i].id)) throw JsonError("especie duplicada: " + species[i].id);
        speciesMap_[species[i].id] = int(i);
    }
    for (size_t i = 0; i < parameters.size(); ++i) parameterMap_[parameters[i].id] = int(i);
}

Model Model::load(const std::string& path) { return fromJson(Json::parseFile(path)); }

static std::vector<std::string> split(const std::string& s, char sep) {
    std::vector<std::string> out;
    std::string cur;
    for (char c : s) {
        if (c == sep) { out.push_back(cur); cur.clear(); }
        else cur += c;
    }
    out.push_back(cur);
    return out;
}

static std::string trim(const std::string& s) {
    size_t a = 0, b = s.size();
    while (a < b && std::isspace(static_cast<unsigned char>(s[a]))) ++a;
    while (b > a && std::isspace(static_cast<unsigned char>(s[b - 1]))) --b;
    return s.substr(a, b - a);
}

void Model::parseEquation(Reaction& r, const Json& km, const Json& hill) {
    std::string eq = r.equation;
    std::string arrow;
    size_t pos = eq.find("<=>");
    if (pos != std::string::npos) { arrow = "<=>"; r.reversible = true; }
    else if ((pos = eq.find("->")) != std::string::npos) { arrow = "->"; r.reversible = false; }
    else throw JsonError("reacción " + r.id + ": falta '->' o '<=>' en la ecuación");

    auto parseSide = [&](const std::string& side, std::vector<Term>& terms) {
        std::string t = trim(side);
        if (t.empty()) return;  // sumidero o fuente (p. ej. secreción de VLDL)
        for (auto& part : split(t, '+')) {
            std::string p = trim(part);
            if (p.empty()) continue;
            std::istringstream is(p);
            Term term;
            std::string first, name;
            is >> first;
            if (std::isdigit(static_cast<unsigned char>(first[0])) || first[0] == '.') {
                term.stoich = std::stod(first);
                is >> name;
            } else name = first;
            term.species = speciesIndex(name);
            if (term.species < 0) throw JsonError("reacción " + r.id + ": especie desconocida '" + name + "'");
            term.K = km[name].number(0.1);
            term.hill = hill[name].number(1.0);
            terms.push_back(term);
        }
    };
    parseSide(eq.substr(0, pos), r.substrates);
    parseSide(eq.substr(pos + arrow.size()), r.products);
}

static Modifier parseModifier(const Model& m, const Json& j, Modifier::Kind kind, const std::string& rid) {
    Modifier mod;
    mod.kind = kind;
    std::string s = j["s"].string();
    mod.label = s;
    auto slash = s.find('/');
    if (slash != std::string::npos) {
        mod.species = m.speciesIndex(trim(s.substr(0, slash)));
        mod.ratioDen = m.speciesIndex(trim(s.substr(slash + 1)));
        if (mod.ratioDen < 0) throw JsonError("reacción " + rid + ": modificador desconocido " + s);
    } else mod.species = m.speciesIndex(s);
    if (mod.species < 0) throw JsonError("reacción " + rid + ": modificador desconocido " + s);
    mod.K = j["K"].number(1.0);
    mod.n = j["n"].number(1.0);
    mod.basal = j["basal"].number(0.0);
    if (j.has("relief")) {
        mod.relief = m.speciesIndex(j["relief"].string());
        if (mod.relief < 0) throw JsonError("reacción " + rid + ": especie de alivio desconocida");
        mod.reliefK = j["reliefK"].number(1.0);
    }
    return mod;
}

static std::vector<std::pair<std::string, double>> pairs(const Json& o) {
    std::vector<std::pair<std::string, double>> out;
    for (auto& kv : o.members()) out.emplace_back(kv.first, kv.second.number());
    return out;
}

Model Model::fromJson(const Json& doc) {
    Model m;
    m.raw = doc;
    const Json& meta = doc["meta"];
    m.name = meta["name"].string("Hepatocito");
    m.version = meta["version"].string("0");
    m.description = meta["description"].string("");
    const Json& consts = doc["constants"];
    m.temperature = consts["temperature"].number(310.15);
    m.deltaPH = consts["delta_pH"].number(0.5);
    m.membraneCapacitance = consts["membrane_capacitance"].number(6.75e-3);

    for (auto& c : doc["compartments"].items()) {
        Compartment comp;
        comp.id = c["id"].string();
        comp.name = c["name"].string(comp.id);
        comp.volume = c["volume"].number(1.0);
        comp.boundary = c["boundary"].isBool() && c["boundary"].boolean();
        m.compartments.push_back(comp);
    }
    m.buildIndex();

    for (auto& s : doc["species"].items()) {
        Species sp;
        sp.id = s["id"].string();
        sp.name = s["name"].string(sp.id);
        sp.formula = s["formula"].string("");
        sp.compartmentId = s["comp"].string();
        sp.compartment = m.compartmentIndex(sp.compartmentId);
        if (sp.compartment < 0) throw JsonError("especie " + sp.id + ": compartimento desconocido " + sp.compartmentId);
        sp.initial = s["init"].number(0.0);
        sp.fixed = m.compartments[sp.compartment].boundary || (s["fixed"].isBool() && s["fixed"].boolean());
        sp.currency = s["currency"].isBool() && s["currency"].boolean();
        sp.polymer = s["polymer"].isBool() && s["polymer"].boolean();
        std::string kind = s["kind"].string("metabolite");
        if (kind == "signal") sp.kind = SpeciesKind::Signal;
        else if (kind == "potential") sp.kind = SpeciesKind::Potential;
        sp.unit = s["unit"].string(sp.kind == SpeciesKind::Potential ? "mV" : "mM");
        m.species.push_back(sp);
    }
    m.buildIndex();
    m.idxCamp = m.speciesIndex("camp");
    m.idxPhospho = m.speciesIndex("phospho");
    m.idxGngGene = m.speciesIndex("gng_gene");
    m.idxLipoGene = m.speciesIndex("lipo_gene");
    m.idxDpsi = m.speciesIndex("dpsi");
    if (m.idxDpsi < 0) throw JsonError("el modelo necesita la especie 'dpsi' (potencial de membrana mitocondrial)");

    for (auto& p : doc["parameters"].items()) {
        Parameter par;
        par.id = p["id"].string();
        par.name = p["name"].string(par.id);
        par.unit = p["unit"].string("");
        par.description = p["description"].string("");
        par.value = p["value"].number(0.0);
        par.min = p["min"].number(0.0);
        par.max = p["max"].number(std::max(1.0, par.value * 10));
        par.logScale = p["log"].isBool() && p["log"].boolean();
        m.parameters.push_back(par);
    }
    m.buildIndex();

    const double RT = m.RT();
    for (auto& rj : doc["reactions"].items()) {
        Reaction r;
        r.id = rj["id"].string();
        r.name = rj["name"].string(r.id);
        r.enzyme = rj["enzyme"].string("");
        r.gene = rj["gene"].string("");
        r.ec = rj["ec"].string("");
        r.ref = rj["ref"].string("");
        r.notes = rj["notes"].string("");
        r.equation = rj["eq"].string();
        for (auto& p : rj["pathways"].items()) r.pathways.push_back(p.string());
        std::string law = rj["law"].string("modular");
        r.law = law == "leak" ? RateLaw::Leak : RateLaw::Modular;
        if (r.law == RateLaw::Modular) m.parseEquation(r, rj["km"], rj["hill"]);
        else r.reversible = false;
        r.vmax = rj["vmax"].number(0.0);
        r.z = rj["z"].number(0.0);
        r.nH = rj["nH"].number(0.0);

        // Los polímeros (glucógeno n → n±1) tienen actividad constante: no cuentan en Δn
        double dn = 0;
        for (auto& t : r.substrates) if (!m.species[t.species].polymer) dn -= t.stoich;
        for (auto& t : r.products) if (!m.species[t.species].polymer) dn += t.stoich;
        if (rj.has("dG0")) {
            r.dG0 = rj["dG0"].number();
            // K'eq en unidades molares → en mM: cada concentración c[M] = c[mM]/1000
            r.keq = std::exp(-r.dG0 * phys::kJ / RT) * std::pow(1000.0, dn);
        }
        if (rj.has("keq")) {
            r.keq = rj["keq"].number();
            if (!rj.has("dG0")) r.dG0 = -RT * std::log(r.keq / std::pow(1000.0, dn)) / phys::kJ;
        }
        r.keqEstimated = rj["estimated"].isBool() && rj["estimated"].boolean();
        if (r.reversible && r.law == RateLaw::Modular && !(r.keq > 0))
            throw JsonError("reacción reversible " + r.id + " sin dG0 ni keq");

        for (auto& a : rj["act"].items()) r.modifiers.push_back(parseModifier(m, a, Modifier::Kind::Activator, r.id));
        for (auto& a : rj["inh"].items()) r.modifiers.push_back(parseModifier(m, a, Modifier::Kind::Inhibitor, r.id));
        for (auto& sj : rj["sig"].items()) {
            SignalControl sc;
            sc.signal = sj["s"].string();
            sc.index = signalIndex(sc.signal);
            if (sc.index < 0) throw JsonError("reacción " + r.id + ": señal desconocida " + sc.signal);
            sc.activeWhenHigh = sj["mode"].string("on") != "off";
            sc.weight = sj["w"].number(1.0);
            r.signals.push_back(sc);
        }
        r.scaleParam = rj["scale"].string("");
        if (!r.scaleParam.empty()) {
            r.scaleIndex = m.parameterIndex(r.scaleParam);
            if (r.scaleIndex < 0) throw JsonError("reacción " + r.id + ": parámetro de escala desconocido " + r.scaleParam);
        }
        if (m.reactionMap_.count(r.id)) throw JsonError("reacción duplicada: " + r.id);
        m.reactionMap_[r.id] = int(m.reactions.size());
        m.reactions.push_back(std::move(r));
    }

    for (auto& pj : doc["pathways"].items()) {
        Pathway pw;
        pw.id = pj["id"].string();
        pw.name = pj["name"].string(pw.id);
        pw.chapter = pj["chapter"].string("");
        pw.organelle = pj["organelle"].string("");
        pw.color = pj["color"].string("#ffffff");
        pw.description = pj["description"].string("");
        pw.layout = pj["layout"];
        for (auto& r : m.reactions)
            for (auto& p : r.pathways)
                if (p == pw.id) pw.reactions.push_back(r.id);
        for (auto& kv : pw.layout.members())
            if (m.speciesIndex(kv.first) < 0)
                throw JsonError("ruta " + pw.id + ": el diagrama usa una especie desconocida " + kv.first);
        m.pathways.push_back(std::move(pw));
    }
    for (auto& r : m.reactions)
        for (auto& p : r.pathways) {
            bool found = false;
            for (auto& pw : m.pathways) found |= pw.id == p;
            if (!found) throw JsonError("reacción " + r.id + ": ruta desconocida " + p);
        }

    for (auto& sj : doc["scenarios"].items()) {
        Scenario sc;
        sc.id = sj["id"].string();
        sc.name = sj["name"].string(sc.id);
        sc.description = sj["description"].string("");
        sc.species = pairs(sj["species"]);
        sc.parameters = pairs(sj["parameters"]);
        sc.enzymes = pairs(sj["enzymes"]);
        for (auto& kv : sc.species)
            if (m.speciesIndex(kv.first) < 0) throw JsonError("escenario " + sc.id + ": especie desconocida " + kv.first);
        for (auto& kv : sc.parameters)
            if (m.parameterIndex(kv.first) < 0) throw JsonError("escenario " + sc.id + ": parámetro desconocido " + kv.first);
        m.scenarios.push_back(std::move(sc));
    }
    return m;
}

}  // namespace cell
