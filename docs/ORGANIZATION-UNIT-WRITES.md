# Organization unit creation

The internal writer validates bilingual fields, acquires a tenant advisory lock before mutation, and uses a single SQL statement to check permission, insert the unit and append an audit record using the internal account ID. The transaction commits both records or neither. It is not registered in the API and runtime insert grants remain withheld. Concurrent permission revocation semantics, atomic rollback tests, signed-token tests and error mapping must be verified before enabling the endpoint. Unit type is currently a validated string, not a managed catalog.
