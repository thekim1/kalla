/**
 * A JSON Schema (2020-12) check for the specs' fixtures against a contract in `contracts/`, without a validator package:
 * it knows the keywords the job result contracts use (type, properties, required, items, enum, minimum, maximum,
 * format uuid) and throws on any other, so a contract that grows a keyword fails here rather than passing unchecked.
 * Returns the list of errors, empty when the value validates.
 */
type Schema = Record<string, unknown>

const KNOWN = new Set(['$schema', '$id', 'title', 'description', 'default', 'type', 'properties', 'required', 'items', 'enum', 'minimum', 'maximum', 'format'])
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

export function validateJson(schema: Schema, value: unknown, path = '$'): string[] {
  const unknown = Object.keys(schema).filter((k) => !KNOWN.has(k))
  if (unknown.length) throw new Error(`${path}: the spec's schema check does not know ${unknown.join(', ')}`)
  const errors: string[] = []
  switch (schema.type) {
    case 'object': {
      if (typeof value !== 'object' || value === null || Array.isArray(value)) return [`${path}: not an object`]
      const record = value as Record<string, unknown>
      for (const name of (schema.required as string[] | undefined) ?? []) if (!(name in record)) errors.push(`${path}.${name}: required`)
      const properties = (schema.properties as Record<string, Schema> | undefined) ?? {}
      for (const [name, child] of Object.entries(record)) {
        if (properties[name]) errors.push(...validateJson(properties[name], child, `${path}.${name}`))
      }
      return errors
    }
    case 'array':
      if (!Array.isArray(value)) return [`${path}: not an array`]
      if (schema.items) value.forEach((item, i) => errors.push(...validateJson(schema.items as Schema, item, `${path}[${i}]`)))
      return errors
    case 'integer':
    case 'number':
      if (typeof value !== 'number' || (schema.type === 'integer' && !Number.isInteger(value))) return [`${path}: not an ${schema.type}`]
      if (typeof schema.minimum === 'number' && value < schema.minimum) errors.push(`${path}: below ${schema.minimum}`)
      if (typeof schema.maximum === 'number' && value > schema.maximum) errors.push(`${path}: above ${schema.maximum}`)
      return errors
    case 'boolean':
      return typeof value === 'boolean' ? errors : [`${path}: not a boolean`]
    case 'string':
      if (typeof value !== 'string') return [`${path}: not a string`]
      if (Array.isArray(schema.enum) && !schema.enum.includes(value)) errors.push(`${path}: ${value} is not one of ${schema.enum.join(', ')}`)
      if (schema.format === 'uuid' && !UUID.test(value)) errors.push(`${path}: not a uuid`)
      return errors
    default:
      throw new Error(`${path}: the spec's schema check does not know type ${String(schema.type)}`)
  }
}
