// Analizador y escritor JSON mínimo (sin dependencias) para el modelo del hepatocito.
#pragma once

#include <map>
#include <memory>
#include <stdexcept>
#include <string>
#include <vector>

namespace cell {

class Json {
public:
    enum class Type { Null, Bool, Number, String, Array, Object };

    Json() = default;
    explicit Json(bool b) : type_(Type::Bool), bool_(b) {}
    explicit Json(double d) : type_(Type::Number), num_(d) {}
    explicit Json(std::string s) : type_(Type::String), str_(std::move(s)) {}

    static Json array();
    static Json object();
    static Json parse(const std::string& text);
    static Json parseFile(const std::string& path);

    Type type() const { return type_; }
    bool isNull() const { return type_ == Type::Null; }
    bool isNumber() const { return type_ == Type::Number; }
    bool isString() const { return type_ == Type::String; }
    bool isArray() const { return type_ == Type::Array; }
    bool isObject() const { return type_ == Type::Object; }
    bool isBool() const { return type_ == Type::Bool; }

    double number() const;
    double number(double fallback) const { return isNumber() ? num_ : fallback; }
    bool boolean() const;
    const std::string& string() const;
    std::string string(const std::string& fallback) const { return isString() ? str_ : fallback; }

    // Arreglos
    size_t size() const;
    const Json& operator[](size_t i) const;
    void push(Json v);
    const std::vector<Json>& items() const { return arr_; }

    // Objetos (se conserva el orden de inserción)
    bool has(const std::string& key) const;
    const Json& operator[](const std::string& key) const;  // Null si no existe
    void set(const std::string& key, Json v);
    const std::vector<std::pair<std::string, Json>>& members() const { return obj_; }

    std::string dump() const;

private:
    Type type_ = Type::Null;
    bool bool_ = false;
    double num_ = 0.0;
    std::string str_;
    std::vector<Json> arr_;
    std::vector<std::pair<std::string, Json>> obj_;

    void dumpTo(std::string& out) const;
    friend class JsonParser;
};

class JsonError : public std::runtime_error {
public:
    using std::runtime_error::runtime_error;
};

}  // namespace cell
