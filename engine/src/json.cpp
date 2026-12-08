#include "cell/json.hpp"

#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <fstream>
#include <sstream>

namespace cell {

static const Json kNull;

Json Json::array() { Json j; j.type_ = Type::Array; return j; }
Json Json::object() { Json j; j.type_ = Type::Object; return j; }

double Json::number() const {
    if (type_ != Type::Number) throw JsonError("se esperaba un número");
    return num_;
}
bool Json::boolean() const {
    if (type_ == Type::Bool) return bool_;
    if (type_ == Type::Number) return num_ != 0.0;
    throw JsonError("se esperaba un booleano");
}
const std::string& Json::string() const {
    if (type_ != Type::String) throw JsonError("se esperaba una cadena");
    return str_;
}
size_t Json::size() const {
    if (type_ == Type::Array) return arr_.size();
    if (type_ == Type::Object) return obj_.size();
    return 0;
}
const Json& Json::operator[](size_t i) const {
    if (type_ != Type::Array || i >= arr_.size()) throw JsonError("índice fuera de rango");
    return arr_[i];
}
void Json::push(Json v) {
    if (type_ == Type::Null) type_ = Type::Array;
    arr_.push_back(std::move(v));
}
bool Json::has(const std::string& key) const {
    if (type_ != Type::Object) return false;
    for (auto& kv : obj_) if (kv.first == key) return true;
    return false;
}
const Json& Json::operator[](const std::string& key) const {
    if (type_ == Type::Object)
        for (auto& kv : obj_) if (kv.first == key) return kv.second;
    return kNull;
}
void Json::set(const std::string& key, Json v) {
    if (type_ == Type::Null) type_ = Type::Object;
    for (auto& kv : obj_) if (kv.first == key) { kv.second = std::move(v); return; }
    obj_.emplace_back(key, std::move(v));
}

// ---------------------------------------------------------------- analizador
class JsonParser {
public:
    explicit JsonParser(const std::string& s) : s_(s) {}

    Json parseDocument() {
        Json v = value();
        ws();
        if (p_ != s_.size()) fail("texto sobrante");
        return v;
    }

private:
    const std::string& s_;
    size_t p_ = 0;

    [[noreturn]] void fail(const std::string& msg) {
        size_t line = 1, col = 1;
        for (size_t i = 0; i < p_ && i < s_.size(); ++i) {
            if (s_[i] == '\n') { ++line; col = 1; } else ++col;
        }
        throw JsonError("JSON: " + msg + " (línea " + std::to_string(line) + ", columna " + std::to_string(col) + ")");
    }

    void ws() {
        while (p_ < s_.size()) {
            char c = s_[p_];
            if (c == ' ' || c == '\t' || c == '\n' || c == '\r') { ++p_; continue; }
            // Se admiten comentarios // y /* */ para documentar el modelo
            if (c == '/' && p_ + 1 < s_.size() && s_[p_ + 1] == '/') {
                while (p_ < s_.size() && s_[p_] != '\n') ++p_;
                continue;
            }
            if (c == '/' && p_ + 1 < s_.size() && s_[p_ + 1] == '*') {
                p_ += 2;
                while (p_ + 1 < s_.size() && !(s_[p_] == '*' && s_[p_ + 1] == '/')) ++p_;
                p_ += 2;
                continue;
            }
            break;
        }
    }

    Json value() {
        ws();
        if (p_ >= s_.size()) fail("fin inesperado");
        char c = s_[p_];
        if (c == '{') return object();
        if (c == '[') return array();
        if (c == '"') return Json(str());
        if (c == 't' && s_.compare(p_, 4, "true") == 0) { p_ += 4; return Json(true); }
        if (c == 'f' && s_.compare(p_, 5, "false") == 0) { p_ += 5; return Json(false); }
        if (c == 'n' && s_.compare(p_, 4, "null") == 0) { p_ += 4; return Json(); }
        return number();
    }

    Json number() {
        const char* begin = s_.c_str() + p_;
        char* end = nullptr;
        double d = std::strtod(begin, &end);
        if (end == begin) fail("valor no válido");
        p_ += static_cast<size_t>(end - begin);
        return Json(d);
    }

    static void appendUtf8(std::string& out, unsigned cp) {
        if (cp < 0x80) out += static_cast<char>(cp);
        else if (cp < 0x800) {
            out += static_cast<char>(0xC0 | (cp >> 6));
            out += static_cast<char>(0x80 | (cp & 0x3F));
        } else if (cp < 0x10000) {
            out += static_cast<char>(0xE0 | (cp >> 12));
            out += static_cast<char>(0x80 | ((cp >> 6) & 0x3F));
            out += static_cast<char>(0x80 | (cp & 0x3F));
        } else {
            out += static_cast<char>(0xF0 | (cp >> 18));
            out += static_cast<char>(0x80 | ((cp >> 12) & 0x3F));
            out += static_cast<char>(0x80 | ((cp >> 6) & 0x3F));
            out += static_cast<char>(0x80 | (cp & 0x3F));
        }
    }

    unsigned hex4() {
        if (p_ + 4 > s_.size()) fail("escape \\u incompleto");
        unsigned v = 0;
        for (int i = 0; i < 4; ++i) {
            char c = s_[p_++];
            v <<= 4;
            if (c >= '0' && c <= '9') v |= unsigned(c - '0');
            else if (c >= 'a' && c <= 'f') v |= unsigned(c - 'a' + 10);
            else if (c >= 'A' && c <= 'F') v |= unsigned(c - 'A' + 10);
            else fail("escape \\u no válido");
        }
        return v;
    }

    std::string str() {
        ++p_;  // comilla
        std::string out;
        while (true) {
            if (p_ >= s_.size()) fail("cadena sin cerrar");
            char c = s_[p_++];
            if (c == '"') break;
            if (c != '\\') { out += c; continue; }
            if (p_ >= s_.size()) fail("escape incompleto");
            char e = s_[p_++];
            switch (e) {
                case '"': out += '"'; break;
                case '\\': out += '\\'; break;
                case '/': out += '/'; break;
                case 'b': out += '\b'; break;
                case 'f': out += '\f'; break;
                case 'n': out += '\n'; break;
                case 'r': out += '\r'; break;
                case 't': out += '\t'; break;
                case 'u': {
                    unsigned cp = hex4();
                    if (cp >= 0xD800 && cp <= 0xDBFF && p_ + 6 <= s_.size() && s_[p_] == '\\' && s_[p_ + 1] == 'u') {
                        p_ += 2;
                        unsigned lo = hex4();
                        cp = 0x10000 + ((cp - 0xD800) << 10) + (lo - 0xDC00);
                    }
                    appendUtf8(out, cp);
                    break;
                }
                default: fail("escape desconocido");
            }
        }
        return out;
    }

    Json array() {
        ++p_;
        Json a = Json::array();
        ws();
        if (p_ < s_.size() && s_[p_] == ']') { ++p_; return a; }
        while (true) {
            a.arr_.push_back(value());
            ws();
            if (p_ >= s_.size()) fail("arreglo sin cerrar");
            char c = s_[p_++];
            if (c == ']') break;
            if (c != ',') fail("se esperaba ',' o ']'");
            ws();
            if (p_ < s_.size() && s_[p_] == ']') { ++p_; break; }  // coma final tolerada
        }
        return a;
    }

    Json object() {
        ++p_;
        Json o = Json::object();
        ws();
        if (p_ < s_.size() && s_[p_] == '}') { ++p_; return o; }
        while (true) {
            ws();
            if (p_ >= s_.size() || s_[p_] != '"') fail("se esperaba una clave");
            std::string key = str();
            ws();
            if (p_ >= s_.size() || s_[p_] != ':') fail("se esperaba ':'");
            ++p_;
            o.obj_.emplace_back(std::move(key), value());
            ws();
            if (p_ >= s_.size()) fail("objeto sin cerrar");
            char c = s_[p_++];
            if (c == '}') break;
            if (c != ',') fail("se esperaba ',' o '}'");
            ws();
            if (p_ < s_.size() && s_[p_] == '}') { ++p_; break; }
        }
        return o;
    }
};

Json Json::parse(const std::string& text) { return JsonParser(text).parseDocument(); }

Json Json::parseFile(const std::string& path) {
    std::ifstream f(path, std::ios::binary);
    if (!f) throw JsonError("no se pudo abrir " + path);
    std::stringstream ss;
    ss << f.rdbuf();
    return parse(ss.str());
}

// ---------------------------------------------------------------- escritor
static void escapeTo(std::string& out, const std::string& s) {
    out += '"';
    for (unsigned char c : s) {
        switch (c) {
            case '"': out += "\\\""; break;
            case '\\': out += "\\\\"; break;
            case '\n': out += "\\n"; break;
            case '\r': out += "\\r"; break;
            case '\t': out += "\\t"; break;
            default:
                if (c < 0x20) {
                    char buf[8];
                    std::snprintf(buf, sizeof buf, "\\u%04x", c);
                    out += buf;
                } else out += static_cast<char>(c);
        }
    }
    out += '"';
}

void Json::dumpTo(std::string& out) const {
    switch (type_) {
        case Type::Null: out += "null"; break;
        case Type::Bool: out += bool_ ? "true" : "false"; break;
        case Type::Number: {
            if (!std::isfinite(num_)) { out += "null"; break; }
            char buf[32];
            std::snprintf(buf, sizeof buf, "%.10g", num_);
            out += buf;
            break;
        }
        case Type::String: escapeTo(out, str_); break;
        case Type::Array: {
            out += '[';
            for (size_t i = 0; i < arr_.size(); ++i) {
                if (i) out += ',';
                arr_[i].dumpTo(out);
            }
            out += ']';
            break;
        }
        case Type::Object: {
            out += '{';
            for (size_t i = 0; i < obj_.size(); ++i) {
                if (i) out += ',';
                escapeTo(out, obj_[i].first);
                out += ':';
                obj_[i].second.dumpTo(out);
            }
            out += '}';
            break;
        }
    }
}

std::string Json::dump() const {
    std::string out;
    dumpTo(out);
    return out;
}

}  // namespace cell
