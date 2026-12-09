/**
 * Feature: bitfield records remain opaque. Strict mode rejects unverified
 * by-value use; partial mode retains only the safe pointer-based API.
 */
struct flags
{
    unsigned int bits : 3;
    int value;
};

void read_flags(struct flags* value);
struct flags make_flags(void);
